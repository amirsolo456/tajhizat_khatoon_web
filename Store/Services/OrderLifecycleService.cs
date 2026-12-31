using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public sealed class OrderLifecycleService(KhatoonDbContext db,OrderSettingsService settings,OrderRehearsalPolicy policy,InventoryService inventory)
{
    public Task<OrderResult> CancelAsync(long customerId,string number,CancellationToken ct)=>TransitionAsync(number,customerId,OrderStatus.Cancelled,null,null,OrderHistoryIdentity.Customer(customerId,"لغو به درخواست مشتری"),null,ct);
    // Called only by the AdminOnly page; identity comes from the authenticated
    // administrator principal, not posted form fields. No general status setter.
    public Task<OrderResult> CancelByAdminAsync(string number,string? revision,string? reason,string adminId,string adminLabel,CancellationToken ct)
    {
        var cleaned=reason?.Replace("\r\n"," ").Replace('\r',' ').Replace('\n',' ').Trim();
        if(string.IsNullOrEmpty(cleaned)||cleaned.Length>500||cleaned.Any(char.IsControl)
            ||string.IsNullOrWhiteSpace(adminId)||adminId.Length>100||string.IsNullOrWhiteSpace(adminLabel)||adminLabel.Length>256
            ||string.IsNullOrEmpty(revision)||revision.Length!=12)
            return Task.FromResult(new OrderResult(OrderOutcome.Invalid,"دلیل لغو معتبر (حداکثر ۵۰۰ نویسه) و نسخه سفارش لازم است."));
        return TransitionAsync(number,null,OrderStatus.Cancelled,null,null,
            new(OrderHistoryActor.Administrator,adminId,adminLabel,cleaned),revision,ct);
    }
    // Not exposed through HTTP, and never invokes or simulates a payment provider.
    // The future verified payment integration must call this only after real provider verification.
    // In 008-D only the disposable integration harness checks the deduction transition.
    public Task<OrderResult> CompleteVerifiedRehearsalPaymentAsync(string number,long verifiedAmountIrr,string reference,CancellationToken ct)
        =>TransitionAsync(number,null,OrderStatus.Paid,verifiedAmountIrr,reference,OrderHistoryIdentity.VerifiedRehearsal(),null,ct);

    // A provider may have accepted money even when a request/verify reply was lost.
    // The global reservation lock serializes this guard with coordinator claims.
    internal static IQueryable<PaymentAttempt> BlockingAttempts(KhatoonDbContext db)=>db.PaymentAttempts.Where(p=>
        p.ApplicationOutcome==PaymentApplicationOutcome.ManualReview ||
        (p.State!=PaymentAttemptState.Created&&p.State!=PaymentAttemptState.RequestRejected&&p.ApplicationOutcome!=PaymentApplicationOutcome.Applied));

    public async Task<int> ExpireDueAsync(CancellationToken ct)
    {
        if(!policy.IsRehearsalDatabase)return 0;
        var now=DateTime.UtcNow;
        var blocked=BlockingAttempts(db);
        var numbers=await db.Orders.AsNoTracking().Where(o=>o.IsRehearsal&&o.Status==OrderStatus.Reserved&&o.ExpiresUtc<=now&&!blocked.Any(p=>p.OrderId==o.Id))
            .OrderBy(o=>o.ExpiresUtc).ThenBy(o=>o.Id).Select(o=>o.Number).Take(100).ToListAsync(ct);
        var count=0;
        foreach(var number in numbers)
        {
            var result=await TransitionAsync(number,null,OrderStatus.Expired,null,null,OrderHistoryIdentity.System("مهلت رزرو به پایان رسید."),null,ct);
            if(result.Outcome==OrderOutcome.Saved)count++;
            db.ChangeTracker.Clear();
        }
        return count;
    }

    private async Task<OrderResult> TransitionAsync(string number,long? customerId,OrderStatus target,long? amount,string? reference,OrderHistoryIdentity actor,string? revision,CancellationToken ct)
    {
        if(!policy.IsRehearsalDatabase||(target==OrderStatus.Paid&&!policy.Enabled))return new(OrderOutcome.Forbidden,"عملیات فقط در محیط آزمایشی مجاز است.");
        if(string.IsNullOrEmpty(number)||number.Length>40)return new(OrderOutcome.NotFound,"سفارش پیدا نشد.");
        if(target==OrderStatus.Paid&&(string.IsNullOrWhiteSpace(reference)||reference.Length>100||amount is null||amount<=0))
            return new(OrderOutcome.Invalid,"اطلاعات تأیید پرداخت معتبر نیست.");
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            await settings.LockAsync(ct);
            var query=db.Orders.Where(o=>o.Number==number&&o.IsRehearsal);
            if(customerId is long id)query=query.Where(o=>o.CustomerId==id&&o.Customer.IsActive);
            var order=await query.Include(o=>o.Items).SingleOrDefaultAsync(ct);
            if(order is null)return new(OrderOutcome.NotFound,"سفارش پیدا نشد.");
            if(revision is not null&&revision!=Convert.ToBase64String(order.RowVersion))
                return new(OrderOutcome.Conflict,"سفارش همزمان تغییر کرده است؛ جزئیات را دوباره بررسی کنید.");
            if(order.Status!=OrderStatus.Reserved)
            {
                if(order.Status==target&&(target!=OrderStatus.Paid||(order.TotalIrr==amount&&order.PaymentReference==reference)))
                {await tx.CommitAsync(ct);return new(OrderOutcome.Saved,"وضعیت قبلاً ثبت شده است.",order.Number);}
                return new(OrderOutcome.Conflict,"این سفارش دیگر رزرو فعال ندارد.");
            }
            if(await BlockingAttempts(db).AnyAsync(p=>p.OrderId==order.Id,ct))
                return new(OrderOutcome.Conflict,"پرداخت نیاز به بررسی دارد؛ تغییر وضعیت رزرو فعلاً مجاز نیست.");
            var now=DateTime.UtcNow;
            if(target==OrderStatus.Expired&&order.ExpiresUtc>now)return new(OrderOutcome.Conflict,"رزرو هنوز منقضی نشده است.");
            var latePayment=target==OrderStatus.Paid&&order.ExpiresUtc<=now;
            if(order.ExpiresUtc<=now){target=OrderStatus.Expired;actor=OrderHistoryIdentity.System("مهلت رزرو به پایان رسید.");}
            if(target==OrderStatus.Paid&&(order.TotalIrr!=amount||
                await db.Orders.AnyAsync(o=>o.PaymentReference==reference&&o.Id!=order.Id,ct)))
                return new(OrderOutcome.Conflict,"مبلغ تأییدشده یا شناسه پرداخت مطابقت ندارد.");
            if(!await inventory.CompleteOrderReservationsAsync(order,target==OrderStatus.Paid,now,ct))
                return new(OrderOutcome.Conflict,"رزرو با موجودی مطابقت ندارد؛ نیاز به بررسی دارد.");
            var previous=order.Status;order.Status=target;order.ModifiedUtc=now;
            OrderHistoryWriter.Record(db,order,previous,actor,now);
            if(target==OrderStatus.Paid)order.PaymentReference=reference;
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            if(latePayment)return new(OrderOutcome.Conflict,"مهلت رزرو پایان یافته؛ پرداخت پذیرفته نشد.",order.Number);
            return new(OrderOutcome.Saved,target==OrderStatus.Expired?"رزرو منقضی و موجودی آزاد شد.":target==OrderStatus.Cancelled?"سفارش لغو و موجودی آزاد شد.":"گردش کسر موجودی ثبت شد.",order.Number);
        }
        catch(DbUpdateException){return new(OrderOutcome.Conflict,"تغییر وضعیت انجام نشد؛ دوباره تلاش کنید.");}
        catch(SqlException){return new(OrderOutcome.Conflict,"تغییر وضعیت انجام نشد؛ دوباره تلاش کنید.");}
        finally{db.ChangeTracker.Clear();}
    }
}

public sealed class OrderExpiryWorker(IServiceScopeFactory scopes,ILogger<OrderExpiryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while(!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope=scopes.CreateAsyncScope();
                var policy=scope.ServiceProvider.GetRequiredService<OrderRehearsalPolicy>();
                if(policy.IsRehearsalDatabase)await scope.ServiceProvider.GetRequiredService<OrderLifecycleService>().ExpireDueAsync(stoppingToken);
                else return;
            }
            catch(OperationCanceledException)when(stoppingToken.IsCancellationRequested){return;}
            catch(Exception e){logger.LogWarning("Rehearsal order expiry will retry ({ErrorType}).",e.GetType().Name);}
            try{await Task.Delay(TimeSpan.FromSeconds(15),stoppingToken);}catch(OperationCanceledException){return;}
        }
    }
}
