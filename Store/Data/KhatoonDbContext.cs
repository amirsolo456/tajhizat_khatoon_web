using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Store.Data;

public sealed class KhatoonDbContext(DbContextOptions<KhatoonDbContext> options) : IdentityDbContext<AdminUser, AdminRole, long>(options)
{
    public DbSet<Category> Categories => Set<Category>(); public DbSet<Brand> Brands => Set<Brand>(); public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductCategory> ProductCategories => Set<ProductCategory>(); public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>(); public DbSet<ProductImage> ProductImages => Set<ProductImage>(); public DbSet<ProductVideo> ProductVideos => Set<ProductVideo>();
    public DbSet<AttributeDefinition> AttributeDefinitions => Set<AttributeDefinition>(); public DbSet<AttributeValue> AttributeValues => Set<AttributeValue>(); public DbSet<ProductSpecification> ProductSpecifications => Set<ProductSpecification>();
    public DbSet<VariantAttributeValue> VariantAttributeValues => Set<VariantAttributeValue>(); public DbSet<PriceTier> PriceTiers => Set<PriceTier>(); public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<InventoryBalance> InventoryBalances => Set<InventoryBalance>(); public DbSet<InventoryTransaction> InventoryTransactions => Set<InventoryTransaction>();

    public DbSet<StockPurchaseReceipt> StockPurchaseReceipts => Set<StockPurchaseReceipt>();
    public DbSet<StockPurchaseReceiptLine> StockPurchaseReceiptLines => Set<StockPurchaseReceiptLine>();

    public DbSet<DeliveryMethod> DeliveryMethods => Set<DeliveryMethod>();
    public DbSet<DeliveryCoverage> DeliveryCoverages => Set<DeliveryCoverage>();
    public DbSet<ProductReview> ProductReviews => Set<ProductReview>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<CustomerAddress> CustomerAddresses => Set<CustomerAddress>();
    public DbSet<CustomerOtp> CustomerOtps => Set<CustomerOtp>();
    public DbSet<Cart> Carts => Set<Cart>();
    public DbSet<CartItem> CartItems => Set<CartItem>();

    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderDeliverySnapshot> OrderDeliverySnapshots => Set<OrderDeliverySnapshot>();
    public DbSet<PaymentInquiryEvidence> PaymentInquiryEvidence => Set<PaymentInquiryEvidence>();
    public DbSet<PaymentReviewResolution> PaymentReviewResolutions => Set<PaymentReviewResolution>();
    public DbSet<OrderFulfillmentEvent> OrderFulfillmentEvents => Set<OrderFulfillmentEvent>();
    public DbSet<PaymentReviewEvent> PaymentReviewEvents => Set<PaymentReviewEvent>();
    public DbSet<PaymentAttempt> PaymentAttempts => Set<PaymentAttempt>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<OrderReservation> OrderReservations => Set<OrderReservation>();
    public DbSet<OrderSettings> OrderSettings => Set<OrderSettings>();
    public DbSet<StoreBranding> StoreBranding => Set<StoreBranding>();
    public DbSet<PublicInformationPage> PublicInformationPages => Set<PublicInformationPage>();
    public DbSet<OrderHistory> OrderStatusHistory => Set<OrderHistory>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.HasDefaultSchema("dbo");
        b.Entity<Customer>(e =>
        {
            e.ToTable("Customers",t=>t.HasCheckConstraint("CK_Customers_DisplayNameDecision","(([DisplayNameDecisionUtc] IS NULL AND [DisplayName] IS NULL AND [DisplayNameConsentUtc] IS NULL) OR ([DisplayNameDecisionUtc] IS NOT NULL AND (([DisplayName] IS NULL AND [DisplayNameConsentUtc] IS NULL) OR ([DisplayName] IS NOT NULL AND LEN([DisplayName]) BETWEEN 2 AND 80 AND [DisplayName] COLLATE Latin1_General_100_BIN2 NOT LIKE N'%[0-9۰-۹٠-٩]%' AND ([DisplayNameConsentUtc] IS NULL OR [DisplayNameConsentUtc] <= [DisplayNameDecisionUtc])))))"));
            e.Property(x=>x.Phone).HasMaxLength(13);
            e.Property(x=>x.Name).HasMaxLength(200);
            e.Property(x=>x.DisplayName).HasMaxLength(80);
            e.HasIndex(x=>x.Phone).IsUnique();
        });
        b.Entity<DeliveryMethod>(e =>
        {
            e.ToTable("DeliveryMethods",t=>
            {
                t.HasCheckConstraint("CK_DeliveryMethods_Name","LEN([Name]) BETWEEN 2 AND 100");
                t.HasCheckConstraint("CK_DeliveryMethods_KindFee","(([Kind] = 1 AND [FeeIrr] IS NOT NULL AND [FeeIrr] >= 0 AND (([FeeIrr] = 0 AND [ZeroFeeConfirmed] = 1) OR ([FeeIrr] > 0 AND [ZeroFeeConfirmed] = 0))) OR ([Kind] = 2 AND [FeeIrr] IS NOT NULL AND [FeeIrr] = 0 AND [ZeroFeeConfirmed] = 1) OR ([Kind] = 3 AND [FeeIrr] IS NULL AND [ZeroFeeConfirmed] = 0))");
                t.HasCheckConstraint("CK_DeliveryMethods_Sort","[SortOrder] BETWEEN 0 AND 10000");
                t.HasCheckConstraint("CK_DeliveryMethods_Pickup","[Kind] <> 2 OR [IsEnabled] = 0 OR ([Instructions] IS NOT NULL AND LEN([Instructions]) > 0)");
            });
            e.Property(x=>x.Name).HasMaxLength(100).IsRequired();
            e.Property(x=>x.Instructions).HasMaxLength(300);
            e.Property(x=>x.RowVersion).IsRowVersion();
            e.HasIndex(x=>x.Name).IsUnique();
            e.HasIndex(x=>new{x.IsEnabled,x.SortOrder});
            e.HasOne(x=>x.ModifiedByAdmin).WithMany().HasForeignKey(x=>x.ModifiedByAdminId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_DeliveryMethods_AdminUsers");
        });
        b.Entity<DeliveryCoverage>(e =>
        {
            e.ToTable("DeliveryCoverages",t=>t.HasCheckConstraint("CK_DeliveryCoverages_Names","LEN([ProvinceKey]) BETWEEN 1 AND 100 AND LEN([ProvinceName]) BETWEEN 1 AND 100 AND (([CityKey] = N'' AND [CityName] IS NULL) OR (LEN([CityKey]) BETWEEN 1 AND 100 AND [CityName] IS NOT NULL AND LEN([CityName]) BETWEEN 1 AND 100))"));
            e.HasKey(x=>new{x.DeliveryMethodId,x.ProvinceKey,x.CityKey});
            e.Property(x=>x.ProvinceKey).HasMaxLength(100).IsRequired();
            e.Property(x=>x.CityKey).HasMaxLength(100).IsRequired();
            e.Property(x=>x.ProvinceName).HasMaxLength(100).IsRequired();
            e.Property(x=>x.CityName).HasMaxLength(100);
            e.HasOne(x=>x.DeliveryMethod).WithMany(x=>x.Coverage).HasForeignKey(x=>x.DeliveryMethodId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_DeliveryCoverages_DeliveryMethods");
        });
        b.Entity<ProductReview>(e =>
        {
            e.ToTable("ProductReviews", t =>
            {
                t.HasCheckConstraint("CK_ProductReviews_Rating", "[Rating] BETWEEN 1 AND 5");
                t.HasCheckConstraint("CK_ProductReviews_Status", "[Status] IN (1, 2, 3, 4) AND ([FeaturedUtc] IS NULL OR ([Status] = 2 AND [PublicConsent] = 1))");
                t.HasCheckConstraint("CK_ProductReviews_Text", "LEN([Text]) BETWEEN 10 AND 1000");
            });
            e.Property(x=>x.Text).HasMaxLength(1000).IsRequired();
            e.Property(x=>x.ModerationReason).HasMaxLength(300);
            e.Property(x=>x.RowVersion).IsRowVersion();
            e.HasIndex(x=>new {x.CustomerId,x.ProductId}).IsUnique();
            e.HasIndex(x=>new {x.ProductId,x.Status,x.SubmittedUtc});
            e.HasIndex(x=>new {x.Status,x.FeaturedUtc});
            e.HasOne(x=>x.Customer).WithMany().HasForeignKey(x=>x.CustomerId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_ProductReviews_Customers");
            e.HasOne(x=>x.Product).WithMany().HasForeignKey(x=>x.ProductId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_ProductReviews_Products");
            e.HasOne(x=>x.ModeratedByAdmin).WithMany().HasForeignKey(x=>x.ModeratedByAdminId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_ProductReviews_AdminUsers");
        });
        b.Entity<CustomerAddress>(e =>
        {
            e.ToTable("CustomerAddresses", t=>t.HasCheckConstraint("CK_CustomerAddresses_PostalCode", "LEN([PostalCode]) = 10 AND [PostalCode] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'"));
            e.Property(x=>x.Title).HasMaxLength(80);
            e.Property(x=>x.RecipientName).HasMaxLength(200);
            e.Property(x=>x.RecipientPhone).HasMaxLength(13);
            e.Property(x=>x.Province).HasMaxLength(100);
            e.Property(x=>x.City).HasMaxLength(100);
            e.Property(x=>x.AddressLine).HasMaxLength(500);
            e.Property(x=>x.Plaque).HasMaxLength(30);
            e.Property(x=>x.Unit).HasMaxLength(30);
            e.Property(x=>x.PostalCode).HasMaxLength(10).IsUnicode(false);
            e.Property(x=>x.RowVersion).IsRowVersion();
            e.HasIndex(x=>new {x.CustomerId,x.Id});
            e.HasIndex(x=>x.CustomerId).IsUnique().HasFilter("[IsDefault] = 1");
            e.HasOne(x=>x.Customer).WithMany().HasForeignKey(x=>x.CustomerId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_CustomerAddresses_Customers");
        });
        b.Entity<CustomerOtp>(e =>
        {
            e.ToTable("CustomerOtps");
            e.Property(x=>x.Phone).HasMaxLength(13);
            e.Property(x=>x.CodeHash).HasMaxLength(64).IsUnicode(false);
            e.HasIndex(x=>x.Phone).IsUnique();
        });

        b.Entity<Cart>(e =>
        {
            e.ToTable("Carts", t =>
            {
                t.HasCheckConstraint("CK_Carts_Owner", "([CustomerId] IS NOT NULL AND [GuestTokenHash] IS NULL AND [ExpiresUtc] IS NULL) OR ([CustomerId] IS NULL AND [GuestTokenHash] IS NOT NULL AND [ExpiresUtc] IS NOT NULL)");
                t.HasCheckConstraint("CK_Carts_Status", "[Status] IN (1, 2, 3)");
            });
            e.Property(x=>x.GuestTokenHash).HasMaxLength(64).IsUnicode(false);
            e.Property(x=>x.RowVersion).IsRowVersion();
            e.HasIndex(x=>x.CustomerId).IsUnique().HasFilter("[CustomerId] IS NOT NULL AND [Status] = 1");
            e.HasIndex(x=>x.GuestTokenHash).IsUnique().HasFilter("[GuestTokenHash] IS NOT NULL AND [Status] = 1");
            e.HasOne(x=>x.Customer).WithMany().HasForeignKey(x=>x.CustomerId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Carts_Customers");
        });
        b.Entity<CartItem>(e =>
        {
            e.ToTable("CartItems", t=>t.HasCheckConstraint("CK_CartItems_Quantity", "[Quantity] > 0"));
            e.HasKey(x=>new {x.CartId,x.ProductVariantId});
            e.HasOne(x=>x.Cart).WithMany(x=>x.Items).HasForeignKey(x=>x.CartId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_CartItems_Carts");
            e.HasOne(x=>x.Variant).WithMany().HasForeignKey(x=>x.ProductVariantId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_CartItems_ProductVariants");
        });

        b.Entity<Order>(e =>
        {
            e.ToTable("Orders", t =>
            {
                t.HasCheckConstraint("CK_Orders_Status", "[Status] IN (1, 2, 3, 4) AND (([Status] = 4 AND [PaymentReference] IS NOT NULL) OR ([Status] <> 4 AND [PaymentReference] IS NULL))");
                t.HasCheckConstraint("CK_Orders_Amounts", "[RetailIrr] > 0 AND [TotalIrr] > 0 AND [DiscountIrr] >= 0 AND [PremiumIrr] >= 0 AND CONVERT(decimal(38,0),[RetailIrr])+[PremiumIrr]-[DiscountIrr]=[TotalIrr]");
                t.HasCheckConstraint("CK_Orders_Expiry", "[ExpiresUtc] > [CreatedUtc]");
                t.HasCheckConstraint("CK_Orders_PostalCode", "LEN([PostalCode]) = 10 AND [PostalCode] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'");
            });
            e.Property(x=>x.Number).HasMaxLength(40);
            e.Property(x=>x.AddressTitle).HasMaxLength(80);
            e.Property(x=>x.RecipientName).HasMaxLength(200);
            e.Property(x=>x.RecipientPhone).HasMaxLength(13);
            e.Property(x=>x.Province).HasMaxLength(100);
            e.Property(x=>x.City).HasMaxLength(100);
            e.Property(x=>x.AddressLine).HasMaxLength(500);
            e.Property(x=>x.Plaque).HasMaxLength(30);
            e.Property(x=>x.Unit).HasMaxLength(30);
            e.Property(x=>x.PostalCode).HasMaxLength(10).IsUnicode(false);
            e.Property(x=>x.PaymentReference).HasMaxLength(100);
            e.Property(x=>x.RowVersion).IsRowVersion();
            e.HasIndex(x=>x.CartId);
            e.HasIndex(x=>new {x.CustomerId,x.OperationId}).IsUnique();
            e.HasIndex(x=>new {x.CustomerId,x.Id});
            e.HasIndex(x=>x.Number).IsUnique();
            e.HasIndex(x=>new {x.Status,x.ExpiresUtc});
            e.HasIndex(x=>x.PaymentReference).IsUnique().HasFilter("[PaymentReference] IS NOT NULL");
            e.HasOne(x=>x.Customer).WithMany().HasForeignKey(x=>x.CustomerId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Orders_Customers");
            e.HasOne(x=>x.Cart).WithMany().HasForeignKey(x=>x.CartId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Orders_Carts");
        });
        b.Entity<OrderDeliverySnapshot>(e =>
        {
            e.ToTable("OrderDeliverySnapshots",t=>
            {
                t.HasCheckConstraint("CK_OrderDeliverySnapshots_Amount","[GoodsIrr] > 0 AND [DeliveryFeeIrr] >= 0 AND [PayableIrr] > 0 AND CONVERT(decimal(38,0),[GoodsIrr])+[DeliveryFeeIrr]=[PayableIrr] AND [PayableIrr] <= 1000000000");
                t.HasCheckConstraint("CK_OrderDeliverySnapshots_Kind","([Kind] = 1 OR ([Kind] = 2 AND [DeliveryFeeIrr] = 0 AND [Instructions] IS NOT NULL AND LEN([Instructions]) > 0))");
                t.HasCheckConstraint("CK_OrderDeliverySnapshots_Identity","[MethodId] > 0 AND [AddressId] > 0 AND LEN([MethodRevision]) = 12 AND LEN([AddressRevision]) = 12 AND LEN([MethodTitle]) BETWEEN 2 AND 100 AND LEN([ProvinceKey]) BETWEEN 1 AND 100 AND LEN([CityKey]) BETWEEN 1 AND 100 AND LEN([ApprovalDigest]) = 64 AND [ApprovalDigest] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-F0-9]%'");
                t.HasCheckConstraint("CK_OrderDeliverySnapshots_Dates","[QuoteIssuedUtc] <= [CreatedUtc] AND [CreatedUtc] < [QuoteExpiresUtc] AND DATEDIFF_BIG(millisecond,[QuoteIssuedUtc],[QuoteExpiresUtc]) <= 900000");
            });
            e.HasKey(x=>x.OrderId);
            e.Property(x=>x.OrderId).ValueGeneratedNever();
            e.Property(x=>x.MethodTitle).HasMaxLength(100).IsRequired();
            e.Property(x=>x.MethodRevision).HasMaxLength(12).IsUnicode(false).IsRequired();
            e.Property(x=>x.AddressRevision).HasMaxLength(12).IsUnicode(false).IsRequired();
            e.Property(x=>x.ProvinceKey).HasMaxLength(100).IsRequired();
            e.Property(x=>x.CityKey).HasMaxLength(100).IsRequired();
            e.Property(x=>x.Instructions).HasMaxLength(300);
            e.Property(x=>x.ApprovalDigest).HasMaxLength(64).IsUnicode(false).IsRequired();
            e.HasOne<Order>().WithMany().HasForeignKey(x=>x.OrderId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_OrderDeliverySnapshots_Orders");
            e.HasOne<DeliveryMethod>().WithMany().HasForeignKey(x=>x.MethodId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_OrderDeliverySnapshots_DeliveryMethods");
        });
        b.Entity<PaymentAttempt>(e =>
        {
            e.ToTable("PaymentAttempts", t =>
            {
                t.HasCheckConstraint("CK_PaymentAttempts_ModeAmount", "[Mode] IN (1, 2, 3) AND [AmountIrr] BETWEEN 1 AND 1000000000 AND ([Mode] <> 3 OR [AmountIrr] >= 1000)");
                t.HasCheckConstraint("CK_PaymentAttempts_State", "[State] IN (1, 2, 3, 4, 5, 6, 7, 8, 9)");
                t.HasCheckConstraint("CK_PaymentAttempts_Authority", "(([State] IN (1,2,3,9) AND [Authority] IS NULL) OR ([State] IN (4,5,6,7,8) AND [Authority] IS NOT NULL AND (([Mode] IN (1,2) AND LEN([Authority]) = 36 AND [Authority] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^a-zA-Z0-9]%' AND LEFT([Authority],1) = CASE [Mode] WHEN 1 THEN 'S' ELSE 'A' END) OR ([Mode] = 3 AND LEN([Authority]) BETWEEN 1 AND 19 AND [Authority] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%' AND LEFT([Authority],1) <> '0' AND TRY_CONVERT(bigint,[Authority]) IS NOT NULL AND TRY_CONVERT(bigint,[Authority]) > 0))))");
                t.HasCheckConstraint("CK_PaymentAttempts_Lease", "(([State] IN (2,5) AND [LeaseToken] IS NOT NULL AND [LeaseUntilUtc] IS NOT NULL AND [LeaseUntilUtc] > [UpdatedUtc]) OR ([State] NOT IN (2,5) AND [LeaseToken] IS NULL AND [LeaseUntilUtc] IS NULL))");
                t.HasCheckConstraint("CK_PaymentAttempts_RequestMac","[RequestIntegrityMac] IS NULL OR ([Mode] IN (2,3) AND [Authority] IS NOT NULL AND LEN([RequestIntegrityMac]) = 64 AND [RequestIntegrityMac] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-F0-9]%')");
                t.HasCheckConstraint("CK_PaymentAttempts_IntegrityMac","[ReceiptIntegrityMac] IS NULL OR ([Mode] IN (2,3) AND [State] = 8 AND LEN([ReceiptIntegrityMac]) = 64 AND [ReceiptIntegrityMac] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-F0-9]%')");
                t.HasCheckConstraint("CK_PaymentAttempts_Receipt", "(([State] = 8 AND [Reference] IS NOT NULL AND [Reference] > 0 AND [EvidenceUtc] IS NOT NULL AND [EvidenceUtc] = [UpdatedUtc]) OR ([State] = 7 AND ([Reference] IS NULL OR [Reference] > 0) AND [EvidenceUtc] IS NOT NULL AND [EvidenceUtc] = [UpdatedUtc]) OR ([State] NOT IN (7,8) AND [Reference] IS NULL AND [EvidenceUtc] IS NULL))");
                t.HasCheckConstraint("CK_PaymentAttempts_Dates", "[UpdatedUtc] >= [CreatedUtc]");
                t.HasCheckConstraint("CK_PaymentAttempts_MerchantVersion", "[MerchantVersion] IS NULL OR [MerchantVersion] <> '00000000-0000-0000-0000-000000000000'");
                t.HasCheckConstraint("CK_PaymentAttempts_LiveBinding", "[Mode] = 1 OR [MerchantVersion] IS NOT NULL");
                t.HasCheckConstraint("CK_PaymentAttempts_LiveRetry", "(([Mode] = 1 AND [VerificationClaims] = 0 AND [NextVerifyUtc] IS NULL) OR ([Mode] IN (2,3) AND [VerificationClaims] BETWEEN 0 AND 3 AND (([VerificationClaims] = 0 AND [NextVerifyUtc] IS NULL) OR ([VerificationClaims] > 0 AND [NextVerifyUtc] IS NOT NULL AND [NextVerifyUtc] > [CreatedUtc]))))");
                t.HasCheckConstraint("CK_PaymentAttempts_Application", "(([ApplicationOutcome] IS NULL AND [ApplicationUtc] IS NULL AND [ReviewReason] IS NULL) OR ([ApplicationOutcome] IS NOT NULL AND [ApplicationOutcome] = 1 AND [State] = 8 AND [Reference] IS NOT NULL AND [MerchantVersion] IS NOT NULL AND [ApplicationUtc] IS NOT NULL AND [ApplicationUtc] >= [UpdatedUtc] AND [ReviewReason] IS NULL) OR ([ApplicationOutcome] IS NOT NULL AND [ApplicationOutcome] = 2 AND [State] NOT IN (2,5) AND [ApplicationUtc] IS NOT NULL AND [ApplicationUtc] >= [UpdatedUtc] AND [ReviewReason] IS NOT NULL AND [ReviewReason] IN (1,2,3,4,5,6,7,8,9,10,11,12)))");
            });
            e.HasKey(x=>x.Id);
            e.Property(x=>x.Id).ValueGeneratedNever();
            e.Property(x=>x.VerificationClaims).HasDefaultValue(0);
            e.Property(x=>x.RequestIntegrityMac).HasMaxLength(64).IsUnicode(false);
            e.Property(x=>x.ReceiptIntegrityMac).HasMaxLength(64).IsUnicode(false);
            e.Property(x=>x.Authority).HasMaxLength(36).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            e.Property(x=>x.RowVersion).IsRowVersion();
            e.HasIndex(x=>x.OrderId).IsUnique();
            e.HasIndex(x=>new {x.Mode,x.Authority}).IsUnique().HasFilter("[Authority] IS NOT NULL");
            e.HasIndex(x=>new {x.Mode,x.Reference}).IsUnique().HasFilter("[Reference] IS NOT NULL");
            e.HasOne<Order>().WithMany().HasForeignKey(x=>x.OrderId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_PaymentAttempts_Orders");
        });
        b.Entity<PaymentInquiryEvidence>(e =>
        {
            e.ToTable("PaymentInquiryEvidence",t=>
            {
                t.HasCheckConstraint("CK_PaymentInquiryEvidence_State","(([State] = 1 AND [CompletedUtc] IS NULL AND [Status] IS NULL) OR ([State] = 2 AND [CompletedUtc] IS NOT NULL AND [CompletedUtc] < [DeadlineUtc] AND [Status] IS NOT NULL AND [Status] BETWEEN 1 AND 5) OR ([State] = 3 AND [CompletedUtc] IS NOT NULL AND [Status] IS NULL))");
                t.HasCheckConstraint("CK_PaymentInquiryEvidence_Dates","[DeadlineUtc] > [RequestedUtc] AND DATEDIFF_BIG(millisecond,[RequestedUtc],[DeadlineUtc]) <= 120000 AND ([CompletedUtc] IS NULL OR [CompletedUtc] >= [RequestedUtc])");
                t.HasCheckConstraint("CK_PaymentInquiryEvidence_Identity","[AdministratorId] > 0 AND [MerchantVersion] <> '00000000-0000-0000-0000-000000000000'");
            });
            e.HasKey(x=>x.Id);
            e.Property(x=>x.Id).ValueGeneratedNever();
            e.HasAlternateKey(x=>new{x.Id,x.PaymentAttemptId});
            e.Property(x=>x.RowVersion).IsRowVersion();
            e.HasIndex(x=>x.PaymentAttemptId).IsUnique().HasFilter("[State] = 1");
            e.HasIndex(x=>new{x.PaymentAttemptId,x.RequestedUtc});
            e.HasOne<PaymentAttempt>().WithMany().HasForeignKey(x=>x.PaymentAttemptId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_PaymentInquiryEvidence_PaymentAttempts");
            e.HasOne<AdminUser>().WithMany().HasForeignKey(x=>x.AdministratorId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_PaymentInquiryEvidence_AdminUsers");
        });
        b.Entity<PaymentReviewResolution>(e =>
        {
            e.ToTable("PaymentReviewResolutions",t=>t.HasCheckConstraint("CK_PaymentReviewResolutions_Amount","[AdministratorId] > 0 AND [PayableIrr] BETWEEN 1 AND 1000000000"));
            e.HasKey(x=>x.Id);
            e.Property(x=>x.Id).ValueGeneratedNever();
            e.HasIndex(x=>x.PaymentAttemptId).IsUnique();
            e.HasOne<PaymentInquiryEvidence>().WithMany().HasForeignKey(x=>new{x.InquiryId,x.PaymentAttemptId})
                .HasPrincipalKey(x=>new{x.Id,x.PaymentAttemptId}).OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_PaymentReviewResolutions_Inquiry");
            e.HasOne<AdminUser>().WithMany().HasForeignKey(x=>x.AdministratorId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_PaymentReviewResolutions_AdminUsers");
        });
        b.Entity<PaymentReviewEvent>(e =>
        {
            e.ToTable("PaymentReviewEvents",t=>t.HasCheckConstraint("CK_PaymentReviewEvents_Action","[AdministratorId] > 0 AND [Action] IN (1, 2, 3)"));
            e.HasKey(x=>x.Id);
            e.Property(x=>x.Id).ValueGeneratedNever();
            e.HasIndex(x=>new{x.PaymentAttemptId,x.RecordedUtc});
            e.HasOne<PaymentAttempt>().WithMany().HasForeignKey(x=>x.PaymentAttemptId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_PaymentReviewEvents_PaymentAttempts");
            e.HasOne<AdminUser>().WithMany().HasForeignKey(x=>x.AdministratorId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_PaymentReviewEvents_AdminUsers");
        });
        b.Entity<OrderItem>(e =>
        {
            e.ToTable("OrderItems", t =>
            {
                t.HasCheckConstraint("CK_OrderItems_Amounts", "[Quantity] > 0 AND [RetailUnitIrr] > 0 AND [UnitIrr] > 0 AND [TotalIrr] > 0 AND [DiscountIrr] >= 0 AND [PremiumIrr] >= 0 AND CONVERT(decimal(38,0),[UnitIrr])*[Quantity]=[TotalIrr] AND CONVERT(decimal(38,0),[RetailUnitIrr])*[Quantity]+[PremiumIrr]-[DiscountIrr]=[TotalIrr]");
            });
            e.HasKey(x=>new {x.OrderId,x.ProductVariantId});
            e.Property(x=>x.ProductName).HasMaxLength(300);
            e.Property(x=>x.ProductSlug).HasMaxLength(200);
            e.Property(x=>x.Sku).HasMaxLength(200);
            e.HasIndex(x=>x.ProductVariantId);
            e.HasOne(x=>x.Order).WithMany(x=>x.Items).HasForeignKey(x=>x.OrderId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_OrderItems_Orders");
            e.HasOne(x=>x.Variant).WithMany().HasForeignKey(x=>x.ProductVariantId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_OrderItems_ProductVariants");
        });
        b.Entity<OrderReservation>(e =>
        {
            e.ToTable("OrderReservations", t =>
            {
                t.HasCheckConstraint("CK_OrderReservations_Quantity", "[Quantity] > 0");
                t.HasCheckConstraint("CK_OrderReservations_Status", "([Status] = 1 AND [CompletedUtc] IS NULL) OR ([Status] IN (2, 3) AND [CompletedUtc] IS NOT NULL)");
            });
            e.HasKey(x=>new {x.OrderId,x.ProductVariantId,x.WarehouseId});
            e.HasIndex(x=>new {x.ProductVariantId,x.WarehouseId});
            e.HasOne<OrderItem>().WithMany().HasForeignKey(x=>new {x.OrderId,x.ProductVariantId})
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_OrderReservations_OrderItems");
            e.HasOne<InventoryBalance>().WithMany().HasForeignKey(x=>new {x.ProductVariantId,x.WarehouseId})
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_OrderReservations_InventoryBalances");
        });
        b.Entity<PublicInformationPage>(e =>
        {
            e.ToTable("PublicInformationPages", t =>
            {
                t.HasCheckConstraint("CK_PublicInformationPages_Kind", "[Kind] BETWEEN 1 AND 7");
                t.HasCheckConstraint("CK_PublicInformationPages_Publication", "(([IsPublished] = 0 AND [PublishedUtc] IS NULL) OR ([IsPublished] = 1 AND [PublishedUtc] IS NOT NULL))");
                t.HasCheckConstraint("CK_PublicInformationPages_PublishedContent", "[IsPublished] = 0 OR (LEN(LTRIM(RTRIM([Title]))) > 0 AND LEN(LTRIM(RTRIM([Body]))) > 0)");
                t.HasCheckConstraint("CK_PublicInformationPages_BodyLength", "DATALENGTH([Body]) <= 24000");
            });
            e.HasKey(x=>x.Kind);
            e.Property(x=>x.Kind).ValueGeneratedNever();
            e.Property(x=>x.Title).HasMaxLength(120).IsRequired();
            e.Property(x=>x.Summary).HasMaxLength(300);
            e.Property(x=>x.Body).HasMaxLength(12000).IsRequired();
            e.Property(x=>x.RowVersion).IsRowVersion();
            e.HasOne(x=>x.ModifiedByAdmin).WithMany().HasForeignKey(x=>x.ModifiedByAdminId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_PublicInformationPages_AdminUsers");
        });
        b.Entity<StoreBranding>(e =>
        {
            e.ToTable("StoreBranding",t=>t.HasCheckConstraint("CK_StoreBranding_Singleton","[Id] = 1 AND LEN([LogoReference]) > 0"));
            e.Property(x=>x.Id).ValueGeneratedNever();
            e.Property(x=>x.LogoReference).HasMaxLength(128);
            e.Property(x=>x.InstagramUrl).HasMaxLength(512);
            e.Property(x=>x.WhatsAppUrl).HasMaxLength(512);
            e.Property(x=>x.YouTubeUrl).HasMaxLength(512);
            e.Property(x=>x.RubikaUrl).HasMaxLength(512);
            e.Property(x=>x.ModifiedBy).HasMaxLength(100);
            e.Property(x=>x.RowVersion).IsRowVersion();
        });
        b.Entity<OrderSettings>(e =>
        {
            e.ToTable("OrderSettings", t =>
            {
                t.HasCheckConstraint("CK_OrderSettings_Singleton", "[Id] = 1 AND [ReservationMinutes] >= 1 AND [ReservationMinutes] <= 1440");
            });
            e.Property(x=>x.Id).ValueGeneratedNever();
            e.Property(x=>x.ModifiedBy).HasMaxLength(100);
            e.Property(x=>x.RowVersion).IsRowVersion();
        });

        b.Entity<OrderFulfillmentEvent>(e =>
        {
            e.ToTable("OrderFulfillmentEvents",t=>
            {
                t.HasCheckConstraint("CK_OrderFulfillmentEvents_Chain","(([Sequence] = 1 AND [State] = 1 AND [PreviousId] IS NULL) OR ([Sequence] = 2 AND [PreviousId] IS NOT NULL AND (([Kind] = 1 AND [State] = 2) OR ([Kind] = 2 AND [State] = 4))) OR ([Sequence] = 3 AND [PreviousId] IS NOT NULL AND (([Kind] = 1 AND [State] = 3) OR ([Kind] = 2 AND [State] = 5)))) AND [Kind] IN (1, 2)");
                t.HasCheckConstraint("CK_OrderFulfillmentEvents_Details","(([State] = 2 AND [Carrier] IS NOT NULL AND LEN([Carrier]) BETWEEN 1 AND 80 AND [Tracking] IS NOT NULL AND LEN([Tracking]) BETWEEN 4 AND 80 AND [Tracking] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^a-zA-Z0-9-]%') OR ([State] <> 2 AND [Carrier] IS NULL AND [Tracking] IS NULL))");
                t.HasCheckConstraint("CK_OrderFulfillmentEvents_Identity","[OrderId] > 0 AND [AdministratorId] > 0 AND [Id] <> '00000000-0000-0000-0000-000000000000' AND ([PreviousId] IS NULL OR ([PreviousId] <> [Id] AND [PreviousId] <> '00000000-0000-0000-0000-000000000000'))");
            });
            e.HasKey(x=>x.Id);
            e.Property(x=>x.Id).ValueGeneratedNever();
            e.Property(x=>x.Carrier).HasMaxLength(80);
            e.Property(x=>x.Tracking).HasMaxLength(80);
            e.HasAlternateKey(x=>new{x.Id,x.OrderId});
            e.HasIndex(x=>new{x.OrderId,x.Sequence}).IsUnique();
            e.HasIndex(x=>new{x.OrderId,x.State}).IsUnique();
            e.HasOne<Order>().WithMany().HasForeignKey(x=>x.OrderId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_OrderFulfillmentEvents_Orders");
            e.HasOne<AdminUser>().WithMany().HasForeignKey(x=>x.AdministratorId).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_OrderFulfillmentEvents_AdminUsers");
            e.HasOne<OrderFulfillmentEvent>().WithMany().HasForeignKey(x=>new{x.PreviousId,x.OrderId})
                .HasPrincipalKey(x=>new{x.Id,x.OrderId}).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK_OrderFulfillmentEvents_Previous");
        });

        b.Entity<OrderHistory>(e =>
        {
            e.ToTable("OrderStatusHistory", t =>
            {
                t.HasCheckConstraint("CK_OrderStatusHistory_Status", "[ToStatus] IN (1, 2, 3, 4) AND (([FromStatus] IS NULL AND (([Actor] = 1 AND [ToStatus] = 1) OR [Actor] = 5)) OR ([FromStatus] IS NOT NULL AND [FromStatus] = 1 AND (([ToStatus] = 2 AND [Actor] IN (1, 2)) OR ([ToStatus] = 3 AND [Actor] = 3) OR ([ToStatus] = 4 AND [Actor] IN (4, 6)))))");
                t.HasCheckConstraint("CK_OrderStatusHistory_Actor", "[Actor] IN (1, 2, 3, 4, 5, 6) AND (([Actor] IN (1, 2) AND [ActorId] IS NOT NULL AND LEN([ActorId]) > 0) OR ([Actor] IN (3, 4, 5, 6) AND [ActorId] IS NULL)) AND ([Actor] <> 2 OR ([ActorLabel] IS NOT NULL AND LEN([ActorLabel]) > 0 AND [Reason] IS NOT NULL AND LEN([Reason]) > 0))");
            });
            e.Property(x=>x.ActorId).HasMaxLength(100);
            e.Property(x=>x.ActorLabel).HasMaxLength(256);
            e.Property(x=>x.Reason).HasMaxLength(500);
            e.HasIndex(x=>new {x.OrderId,x.Id});
            e.HasOne(x=>x.Order).WithMany().HasForeignKey(x=>x.OrderId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_OrderStatusHistory_Orders");
        });

        // Match the existing handwritten migrations and the inspected LocalDB schema.
        // Do not rename or rebuild existing keys just to match EF naming conventions.
        b.Entity<AdminUser>(e => e.ToTable("AdminUsers"));
        b.Entity<AdminRole>(e => e.ToTable("AdminRoles"));
        b.Entity<IdentityUserClaim<long>>(e =>
        {
            e.ToTable("AdminUserClaims");
            e.HasOne<AdminUser>().WithMany().HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_AdminUserClaims_Users");
        });
        b.Entity<IdentityRoleClaim<long>>(e =>
        {
            e.ToTable("AdminRoleClaims");
            e.HasOne<AdminRole>().WithMany().HasForeignKey(x => x.RoleId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_AdminRoleClaims_Roles");
        });
        b.Entity<IdentityUserLogin<long>>(e =>
        {
            e.ToTable("AdminUserLogins");
            e.Property(x => x.LoginProvider).HasMaxLength(128);
            e.Property(x => x.ProviderKey).HasMaxLength(128);
            e.HasOne<AdminUser>().WithMany().HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_AdminUserLogins_Users");
        });
        b.Entity<IdentityUserToken<long>>(e =>
        {
            e.ToTable("AdminUserTokens");
            e.Property(x => x.LoginProvider).HasMaxLength(128);
            e.Property(x => x.Name).HasMaxLength(128);
            e.HasOne<AdminUser>().WithMany().HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_AdminUserTokens_Users");
        });
        b.Entity<IdentityUserRole<long>>(e =>
        {
            e.ToTable("AdminUserRoles");
            e.HasOne<AdminUser>().WithMany().HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_AdminUserRoles_Users");
            e.HasOne<AdminRole>().WithMany().HasForeignKey(x => x.RoleId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("FK_AdminUserRoles_Roles");
        });

        b.Entity<Category>(e =>
        {
            e.ToTable("Categories");
            e.Property(x => x.Slug).HasMaxLength(200);
            e.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
            e.HasIndex(x => x.Slug).IsUnique();
            e.HasOne(x => x.Parent).WithMany(x => x.Children).HasForeignKey(x => x.ParentId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Categories_Parent");
        });
        b.Entity<Brand>(e =>
        {
            e.ToTable("Brands");
            e.Property(x => x.Slug).HasMaxLength(200);
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.HasIndex(x => x.Slug).IsUnique();
        });
        b.Entity<Product>(e =>
        {
            e.ToTable("Products", t => t.HasCheckConstraint("CK_Products_MinimumOrderQuantity", "[MinimumOrderQuantity] > 0"));
            e.Property(x => x.MinimumOrderQuantity).HasDefaultValue(1);
            e.Property(x => x.Slug).HasMaxLength(200);
            e.Property(x => x.PersianName).HasMaxLength(300).IsRequired();
            e.HasIndex(x => x.Slug).IsUnique();
            e.HasIndex(x => new { x.IsPublished, x.IsActive, x.IsArchived });
            e.HasOne(x => x.Brand).WithMany(x => x.Products).HasForeignKey(x => x.BrandId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Products_Brands");
        });
        b.Entity<ProductCategory>(e =>
        {
            e.ToTable("ProductCategories");
            e.HasKey(x => new { x.ProductId, x.CategoryId });
            e.HasOne(x => x.Product).WithMany(x => x.ProductCategories).HasForeignKey(x => x.ProductId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_ProductCategories_Products");
            e.HasOne(x => x.Category).WithMany(x => x.ProductCategories).HasForeignKey(x => x.CategoryId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_ProductCategories_Categories");
        });
        b.Entity<ProductVariant>(e =>
        {
            e.ToTable("ProductVariants");
            e.Property(x => x.Sku).HasMaxLength(200);
            e.Property(x => x.RetailPriceIrr).HasColumnType("bigint");
            e.HasIndex(x => x.Sku).IsUnique();
            e.HasOne(x => x.Product).WithMany(x => x.Variants).HasForeignKey(x => x.ProductId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_ProductVariants_Products");
        });
        b.Entity<ProductImage>(e =>
        {
            e.ToTable("ProductImages");
            e.HasIndex(x => new { x.ProductId, x.DisplayOrder });
            e.HasOne(x => x.Product).WithMany(x => x.Images).HasForeignKey(x => x.ProductId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_ProductImages_Products");
        });
        b.Entity<ProductVideo>(e =>
        {
            e.ToTable("ProductVideos");
            e.Property(x=>x.FileReference).HasMaxLength(80);
            e.Property(x=>x.PosterReference).HasMaxLength(80);
            e.Property(x=>x.Title).HasMaxLength(300);
            e.HasIndex(x=>x.FileReference).IsUnique();
            e.HasIndex(x=>new {x.ProductId,x.DisplayOrder});
            e.HasOne(x=>x.Product).WithMany(x=>x.Videos).HasForeignKey(x=>x.ProductId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_ProductVideos_Products");
        });
        b.Entity<AttributeDefinition>(e =>
        {
            e.ToTable("AttributeDefinitions");
            e.Property(x => x.Slug).HasMaxLength(200);
            e.HasIndex(x => x.Slug).IsUnique();
        });
        b.Entity<AttributeValue>(e =>
        {
            e.ToTable("AttributeValues");
            e.Property(x => x.Value).HasMaxLength(200).IsRequired();
            e.HasIndex(x => new { x.AttributeDefinitionId, x.Value }).IsUnique()
                .HasDatabaseName("IX_AttributeValues_Definition_Value");
            e.HasOne(x => x.Definition).WithMany(x => x.Values).HasForeignKey(x => x.AttributeDefinitionId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_AttributeValues_Definitions");
        });
        b.Entity<ProductSpecification>(e =>
        {
            e.ToTable("ProductSpecifications");
            e.HasOne(x => x.Product).WithMany(x => x.Specifications).HasForeignKey(x => x.ProductId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_ProductSpecifications_Products");
        });
        b.Entity<VariantAttributeValue>(e =>
        {
            e.ToTable("VariantAttributeValues");
            e.HasKey(x => new { x.ProductVariantId, x.AttributeValueId });
            e.HasOne(x => x.Variant).WithMany(x => x.AttributeValues).HasForeignKey(x => x.ProductVariantId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_VariantAttributeValues_Variants");
            e.HasOne(x => x.AttributeValue).WithMany(x => x.Variants).HasForeignKey(x => x.AttributeValueId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_VariantAttributeValues_Values");
        });
        b.Entity<PriceTier>(e =>
        {
            e.ToTable("PriceTiers", t => t.HasCheckConstraint("CK_PriceTier_Quantity",
                "MinimumQuantity > 0 AND (MaximumQuantity IS NULL OR MaximumQuantity >= MinimumQuantity)"));
            e.HasIndex(x => new { x.ProductVariantId, x.MinimumQuantity }).IsUnique()
                .HasDatabaseName("IX_PriceTiers_Variant_Minimum");
            e.HasOne(x => x.Variant).WithMany(x => x.PriceTiers).HasForeignKey(x => x.ProductVariantId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_PriceTiers_Variants");
        });
        b.Entity<Warehouse>(e =>
        {
            e.ToTable("Warehouses");
            e.Property(x => x.Code).HasMaxLength(200);
            e.HasIndex(x => x.Code).IsUnique();
        });
        b.Entity<InventoryBalance>(e =>
        {
            e.ToTable("InventoryBalances", t => t.HasCheckConstraint("CK_InventoryBalance_Quantities",
                "OnHandQuantity >= 0 AND ReservedQuantity >= 0 AND ReservedQuantity <= OnHandQuantity"));
            e.HasKey(x => new { x.ProductVariantId, x.WarehouseId });
            e.Property(x => x.RowVersion).IsRowVersion();
            e.Property(x => x.Id).HasDefaultValue(0L);
            e.Property(x => x.CreatedUtc).HasDefaultValueSql("SYSUTCDATETIME()");
            e.Property(x => x.ModifiedUtc).HasDefaultValueSql("SYSUTCDATETIME()");
            e.Property(x => x.IsActive).HasDefaultValue(true);
            e.Property(x => x.IsArchived).HasDefaultValue(false);
            e.HasOne(x => x.Variant).WithMany(x => x.InventoryBalances).HasForeignKey(x => x.ProductVariantId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_InventoryBalances_Variants");
            e.HasOne(x => x.Warehouse).WithMany(x => x.Balances).HasForeignKey(x => x.WarehouseId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_InventoryBalances_Warehouses");
        });
        b.Entity<InventoryTransaction>(e =>
        {
            e.ToTable("InventoryTransactions");
            e.HasOne(x => x.Variant).WithMany().HasForeignKey(x => x.ProductVariantId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_InventoryTransactions_Variants");
            e.HasOne(x => x.Warehouse).WithMany(x => x.Transactions).HasForeignKey(x => x.WarehouseId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_InventoryTransactions_Warehouses");
        });

        b.Entity<StockPurchaseReceipt>(e =>
        {
            e.ToTable("StockPurchaseReceipts", t =>
            {
                t.HasCheckConstraint("CK_StockPurchaseReceipts_Supplier","LEN(SupplierName) BETWEEN 1 AND 200 AND (SupplierInvoiceNumber IS NULL OR LEN(SupplierInvoiceNumber) BETWEEN 1 AND 100)");
                t.HasCheckConstraint("CK_StockPurchaseReceipts_Amounts","LineCount BETWEEN 1 AND 50 AND TotalCostIrr > 0");
            });
            e.HasKey(x=>x.OperationId); e.Property(x=>x.OperationId).ValueGeneratedNever();
            e.Property(x=>x.SupplierName).HasMaxLength(200).IsRequired();
            e.Property(x=>x.SupplierInvoiceNumber).HasMaxLength(100);
            e.HasIndex(x=>new{x.PurchaseDate,x.OperationId}).IsDescending(true,false)
                .HasDatabaseName("IX_StockPurchaseReceipts_PurchaseDate");
            e.HasOne(x=>x.Administrator).WithMany().HasForeignKey(x=>x.AdministratorId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_StockPurchaseReceipts_AdminUsers");
        });
        b.Entity<StockPurchaseReceiptLine>(e =>
        {
            e.ToTable("StockPurchaseReceiptLines",t=>t.HasCheckConstraint("CK_StockPurchaseReceiptLines_Values","LineNumber BETWEEN 1 AND 50 AND UnitCostIrr > 0 AND LEN(ProductName)>0 AND LEN(Sku)>0 AND LEN(WarehouseName)>0"));
            e.HasKey(x=>new{x.OperationId,x.LineNumber});
            e.Property(x=>x.ProductName).HasMaxLength(400).IsRequired();
            e.Property(x=>x.Sku).HasMaxLength(200).IsRequired();
            e.Property(x=>x.WarehouseName).HasMaxLength(400).IsRequired();
            e.HasIndex(x=>x.MovementId).IsUnique().HasDatabaseName("UQ_StockPurchaseReceiptLines_Movement");
            e.HasOne(x=>x.Receipt).WithMany(x=>x.Lines).HasForeignKey(x=>x.OperationId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_StockPurchaseReceiptLines_Receipts");
            e.HasOne(x=>x.Movement).WithMany().HasForeignKey(x=>x.MovementId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_StockPurchaseReceiptLines_InventoryTransactions");
        });

        foreach (var e in b.Model.GetEntityTypes().Where(x => typeof(AuditedEntity).IsAssignableFrom(x.ClrType)))
        {
            e.FindProperty(nameof(AuditedEntity.Id))!.SetColumnType("bigint");
            e.FindProperty(nameof(AuditedEntity.CreatedUtc))!.SetColumnType("datetime2");
            e.FindProperty(nameof(AuditedEntity.ModifiedUtc))!.SetColumnType("datetime2");
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess) { Stamp(); return base.SaveChanges(acceptAllChangesOnSuccess); }
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default) { Stamp(); return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken); }
    private void Stamp()
    {
        if (ChangeTracker.Entries<StockPurchaseReceipt>().Any(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<StockPurchaseReceiptLine>().Any(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Purchase receipts are immutable and may only be posted atomically.");
        if (ChangeTracker.Entries<InventoryTransaction>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("سوابق گردش موجودی قابل ویرایش یا حذف نیستند.");
        if (ChangeTracker.Entries<OrderFulfillmentEvent>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Fulfillment history is immutable.");
        if (ChangeTracker.Entries<OrderHistory>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("تاریخچه سفارش قابل ویرایش یا حذف نیست.");
        if (ChangeTracker.Entries<OrderDeliverySnapshot>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Frozen delivery evidence is immutable.");
        if (ChangeTracker.Entries<PaymentReviewResolution>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Payment review resolution is immutable.");
        foreach(var observation in ChangeTracker.Entries<PaymentInquiryEvidence>())
        {
            if(observation.State==EntityState.Deleted||
               observation.State==EntityState.Modified&&(
                observation.Property(x=>x.State).OriginalValue!=PaymentInquiryState.Pending||
                observation.Property(x=>x.PaymentAttemptId).IsModified||observation.Property(x=>x.MerchantVersion).IsModified||
                observation.Property(x=>x.AdministratorId).IsModified||observation.Property(x=>x.RequestedUtc).IsModified||
                observation.Property(x=>x.DeadlineUtc).IsModified||observation.Property(x=>x.RowVersion).IsModified))
                throw new InvalidOperationException("Payment inquiry evidence is immutable.");
        }
        if (ChangeTracker.Entries<PaymentReviewEvent>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Payment review audit is immutable.");
        foreach (var attempt in ChangeTracker.Entries<PaymentAttempt>())
        {
            if (attempt.State == EntityState.Deleted ||
                (attempt.State == EntityState.Modified &&
                 (attempt.Property(x=>x.OrderId).IsModified || attempt.Property(x=>x.Mode).IsModified ||
                  attempt.Property(x=>x.AmountIrr).IsModified || attempt.Property(x=>x.CreatedUtc).IsModified ||
                  (attempt.Property(x=>x.Authority).OriginalValue is not null && attempt.Property(x=>x.Authority).IsModified) ||
                  (attempt.Property(x=>x.Reference).OriginalValue is not null && attempt.Property(x=>x.Reference).IsModified) ||
                  (attempt.Property(x=>x.EvidenceUtc).OriginalValue is not null && attempt.Property(x=>x.EvidenceUtc).IsModified) ||
                  (attempt.Property(x=>x.RequestIntegrityMac).OriginalValue is not null && attempt.Property(x=>x.RequestIntegrityMac).IsModified) ||
                  (attempt.Property(x=>x.ReceiptIntegrityMac).OriginalValue is not null && attempt.Property(x=>x.ReceiptIntegrityMac).IsModified) ||
                  attempt.Property(x=>x.MerchantVersion).IsModified ||
                  attempt.Property(x=>x.VerificationClaims).IsModified && attempt.Property(x=>x.VerificationClaims).CurrentValue < attempt.Property(x=>x.VerificationClaims).OriginalValue ||
                  (attempt.Property(x=>x.ApplicationOutcome).OriginalValue is not null && attempt.Property(x=>x.ApplicationOutcome).IsModified) ||
                  (attempt.Property(x=>x.ApplicationUtc).OriginalValue is not null && attempt.Property(x=>x.ApplicationUtc).IsModified) ||
                  (attempt.Property(x=>x.ReviewReason).OriginalValue is not null && attempt.Property(x=>x.ReviewReason).IsModified))))
                throw new InvalidOperationException("Payment evidence is immutable.");
        }
        foreach (var e in ChangeTracker.Entries<AuditedEntity>().Where(x => x.State is EntityState.Added or EntityState.Modified)) e.Entity.ModifiedUtc = DateTime.UtcNow;
    }
}
