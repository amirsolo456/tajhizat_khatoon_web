using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public sealed class StockPurchaseInput
{
    public Guid OperationId { get; set; }
    public string? SupplierName { get; set; }
    public string? SupplierInvoiceNumber { get; set; }
    public string? PurchaseDate { get; set; }
    public List<StockPurchaseLineInput> Lines { get; set; } = [];
}
public sealed class StockPurchaseLineInput
{
    public long VariantId { get; set; }
    public long WarehouseId { get; set; }
    public string? ExpectedVersion { get; set; }
    public string? Quantity { get; set; }
    public string? UnitCostToman { get; set; }
}
public sealed record StockPurchaseResult(bool Succeeded,string Message,Guid OperationId,bool Duplicate=false);
public sealed record StockPurchasePair(long VariantId,long WarehouseId,string ProductName,string Sku,string Warehouse,long Physical,long Reserved,string? Version,bool Eligible);

/// <summary>Admin-only purchase receipt boundary; exact SQL transaction owns all stock changes and immutable receipts.</summary>
public sealed class StockPurchaseService(KhatoonDbContext db)
{
    public async Task<StockPurchasePair?> PairAsync(long variantId,long warehouseId,CancellationToken ct)
    {
        var v=await db.ProductVariants.AsNoTracking().Where(x=>x.Id==variantId)
            .Select(x=>new{x.Id,x.Sku,x.Product.PersianName,Archived=x.IsArchived||x.Product.IsArchived}).SingleOrDefaultAsync(ct);
        var w=await db.Warehouses.AsNoTracking().Where(x=>x.Id==warehouseId)
            .Select(x=>new{x.Id,x.Name,x.IsActive,x.IsArchived}).SingleOrDefaultAsync(ct);
        if(v is null||w is null)return null;
        var b=await db.InventoryBalances.AsNoTracking().SingleOrDefaultAsync(x=>x.ProductVariantId==variantId&&x.WarehouseId==warehouseId,ct);
        return new(v.Id,w.Id,v.PersianName,v.Sku,w.Name,b?.OnHandQuantity??0,b?.ReservedQuantity??0,
            b is null?null:Convert.ToBase64String(b.RowVersion),!v.Archived&&w.IsActive&&!w.IsArchived&&(b is null||b.IsActive&&!b.IsArchived));
    }

    public Task<List<StockPurchaseReceipt>> RecentAsync(CancellationToken ct)=>db.StockPurchaseReceipts.AsNoTracking()
        .OrderByDescending(x=>x.CreatedUtc).ThenByDescending(x=>x.OperationId).Take(50).ToListAsync(ct);
    public Task<StockPurchaseReceipt?> FindAsync(Guid operationId,CancellationToken ct)=>db.StockPurchaseReceipts.AsNoTracking()
        .Include(x=>x.Lines.OrderBy(l=>l.LineNumber)).ThenInclude(x=>x.Movement)
        .SingleOrDefaultAsync(x=>x.OperationId==operationId,ct);

    private static bool PositiveInteger(string? raw,out long value)
    {
        // No decimal, sign or exponent. Accept ordinary Persian/Arabic digits and display separators.
        value=0;if(raw is null||raw.Length>64)return false;
        var normalized=CatalogRules.SearchText(raw).Replace(",","").Replace("٬","");
        return normalized.Length is >0 and <=19&&normalized.All(c=>c is >= '0' and <= '9')
            &&long.TryParse(normalized,NumberStyles.None,CultureInfo.InvariantCulture,out value)&&value>0;
    }

    public async Task<StockPurchaseResult> PostAsync(StockPurchaseInput input,string? actor,CancellationToken ct)
    {
        StockPurchaseResult Invalid(string message)=>new(false,message,input.OperationId);
        if(input.OperationId==Guid.Empty||!long.TryParse(actor,NumberStyles.None,CultureInfo.InvariantCulture,out var administratorId)||administratorId<=0)
            return Invalid("شناسه عملیات یا کاربر معتبر نیست.");
        var supplier=input.SupplierName?.Trim();var reference=input.SupplierInvoiceNumber?.Trim();
        if(string.IsNullOrWhiteSpace(supplier)||supplier.Length>200||reference?.Length>100
            || supplier.Any(char.IsControl)||reference?.Any(char.IsControl)==true)
            return Invalid("نام تأمین‌کننده و شماره فاکتور را بررسی کنید.");
        if(!DateOnly.TryParseExact(input.PurchaseDate,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)
            ||date<new DateOnly(1900,1,1)||date>DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(210)))
            return Invalid("تاریخ خرید معتبر نیست.");
        if(input.Lines is null||input.Lines.Count is <1 or >50||input.Lines.Any(l=>l.VariantId<=0||l.WarehouseId<=0)
            ||input.Lines.Select(l=>(l.VariantId,l.WarehouseId)).Distinct().Count()!=input.Lines.Count)
            return Invalid("حداکثر ۵۰ سطر متفاوت کالا / انبار ثبت کنید.");
        using var lines=new DataTable();
        lines.Columns.Add("LineNumber",typeof(byte));lines.Columns.Add("ProductVariantId",typeof(long));
        lines.Columns.Add("WarehouseId",typeof(long));lines.Columns.Add("Quantity",typeof(int));
        lines.Columns.Add("UnitCostIrr",typeof(long));lines.Columns.Add("ExpectedVersion",typeof(byte[]));
        long total=0;
        for(var i=0;i<input.Lines.Count;i++)
        {
            var l=input.Lines[i];
            if(!PositiveInteger(l.Quantity,out var quantity)||quantity>int.MaxValue||!PositiveInteger(l.UnitCostToman,out var cost)||cost>CatalogRules.MaxToman)
                return Invalid("تعداد و قیمت واحد خرید هر سطر باید عدد صحیح مثبت و معتبر باشند.");
            var irr=CatalogRules.TomanToIrr(cost);
            try{total=checked(total+checked(quantity*irr));}catch(OverflowException){return Invalid("جمع فاکتور خارج از محدوده مجاز است.");}
            byte[]? version=null;
            if(!string.IsNullOrEmpty(l.ExpectedVersion))
            {
                try{version=Convert.FromBase64String(l.ExpectedVersion);}catch(FormatException){return Invalid("نسخه موجودی معتبر نیست.");}
                if(version.Length!=8)return Invalid("نسخه موجودی معتبر نیست.");
            }
            lines.Rows.Add((byte)(i+1),l.VariantId,l.WarehouseId,(int)quantity,irr,version is null?DBNull.Value:version);
        }
        if(db.Database.CurrentTransaction is not null)return Invalid("ثبت فاکتور باید در عملیات مستقل انجام شود.");
        var connection=(SqlConnection)db.Database.GetDbConnection();
        var opened=connection.State!=ConnectionState.Open;
        try
        {
            if(opened)await connection.OpenAsync(ct);
            await using var command=connection.CreateCommand();
            command.CommandType=CommandType.StoredProcedure; command.CommandText="dbo.PostStockPurchaseReceipt";command.CommandTimeout=60;
            command.Parameters.Add("@OperationId",SqlDbType.UniqueIdentifier).Value=input.OperationId;
            command.Parameters.Add("@SupplierName",SqlDbType.NVarChar,4000).Value=supplier;
            command.Parameters.Add("@SupplierInvoiceNumber",SqlDbType.NVarChar,4000).Value=string.IsNullOrEmpty(reference)?DBNull.Value:reference;
            command.Parameters.Add("@PurchaseDate",SqlDbType.Date).Value=date.ToDateTime(TimeOnly.MinValue);
            command.Parameters.Add("@AdministratorId",SqlDbType.BigInt).Value=administratorId;
            command.Parameters.Add(new SqlParameter("@Lines",SqlDbType.Structured){TypeName="dbo.StockPurchaseReceiptInput",Value=lines});
            await using var reader=await command.ExecuteReaderAsync(ct);
            if(!await reader.ReadAsync(ct)||reader.GetGuid(0)!=input.OperationId||reader.GetInt64(2)!=total)
                return Invalid("پاسخ ثبت نامشخص است؛ با همان شناسه فاکتور را بررسی کنید.");
            var duplicate=reader.GetBoolean(1);
            return new(true,duplicate?"فاکتور قبلاً ثبت شده است؛ موجودی دوباره افزایش نیافت.":"فاکتور و همه گردش‌های موجودی ثبت شدند.",input.OperationId,duplicate);
        }
        catch(SqlException e)
        {
            return Invalid(e.Number switch
            {
                51106=>"دسترسی مدیر معتبر نیست.",
                51107=>"این شناسه قبلاً با اطلاعات دیگری ثبت شده است.",
                51108=>"کالا یا انبار انتخابی معتبر نیست.",
                51109=>"موجودی تغییر کرده است؛ فرم را تازه‌سازی کنید.",
                51110=>"موجودی یا رزرو خارج از محدوده مجاز است.",
                _=>"نتیجه ثبت قطعی نیست؛ با همین شناسه دوباره تلاش یا فاکتور را بررسی کنید."
            });
        }
        finally{if(opened)await connection.CloseAsync();}
    }
}
