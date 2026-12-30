# راه‌اندازی آزمایشی نسخه 006 خاتون روی ویندوز

این راهنما مخصوص دیتابیس آزمایشی `KhatoonEquipmentDb_Rehearsal` است. در تصویر SSMS هر دو دیتابیس دیده می‌شوند؛ دیتابیس اصلی `KhatoonEquipmentDb` را انتخاب نکنید. اگر نسخه آزمایشی قدیمی است، ابتدا از اصلی نسخه پشتیبان تهیه کنید و آن را با نام جداگانه تست کنید. هیچ دستور زیر برای اعمال تغییرات به دیتابیس اصلی نیست.

## ۱. دریافت شاخه و ابزار فیلم

از ریشه مخزن در PowerShell:

```powershell
git switch feature/admin-catalog-006
git pull --ff-only origin feature/admin-catalog-006
winget install --id Gyan.FFmpeg --exact
```

اگر FFmpeg از قبل موجود است نصب مجدد لازم نیست. PowerShell/Visual Studio را پس از نصب باز کنید و چک کنید:

```powershell
ffmpeg -version
ffprobe -version
dotnet --version
dotnet ef --version
```

.NET 10 و dotnet-ef 10.0.16 لازم است. اگر EF CLI در دسترس نیست، قبل از نصب ابزار جدید بررسی کنید یا از Package Manager Console نسخه متناظر EF استفاده کنید.

## ۲. انتخاب صریح دیتابیس آزمایشی و تولید اسکریپت

در همان PowerShell از ریشه مخزن:

```powershell
$rehearsal = 'Server=(localdb)\MSSQLLocalDB;Database=KhatoonEquipmentDb_Rehearsal;Integrated Security=True;Encrypt=True;TrustServerCertificate=True;'
$env:ConnectionStrings__KhatoonEquipmentDb = $rehearsal
$env:ASPNETCORE_ENVIRONMENT = 'Production'
$env:Catalog__SeedDemoData = 'false'
$env:Media__StoragePath = 'D:\KhatoonMedia_Rehearsal'
dotnet ef migrations list --project .\Store --startup-project .\Store --connection $rehearsal
dotnet ef migrations script --idempotent --project .\Store --startup-project .\Store --output KhatoonReviewedMigrations.sql
```

فایل اسکریپت حاصل فقط برای بازبینی است. همان اسکریپت در GitHub Actions، artifact به نام khatoon-006-verification نیز تولید می‌شود. در SSMS پیش از هر اجرای SQL این دستور را در پنجره Query جدید اجرا کنید:

```sql
USE [KhatoonEquipmentDb_Rehearsal];
SELECT DB_NAME() AS DatabaseName;
SELECT MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;
```

اگر نسخه آزمایشی فقط دو migration اولیه دارد، migration تطبیق ساختار قبلی نیز لازم است؛ اگر از قبل اعمال شده، فقط AddProductVideos جدید مانده است. هیچ migration قدیمی حذف یا تغییر نمی‌کند.

## ۳. فقط پس از بازبینی اسکریپت، روی نسخه آزمایشی اعمال کنید

```powershell
if ($rehearsal -notmatch 'Database=KhatoonEquipmentDb_Rehearsal;') { throw 'Wrong database' }
dotnet ef database update --project .\Store --startup-project .\Store --connection $rehearsal
```

در SSMS (Query با دیتابیس آزمایشی) چهار migration را بررسی کنید؛ جدول جدید dbo.ProductVideos باید وجود داشته باشد. `scripts/check-catalog-schema.sql` فقط خواندنی است. تعداد محصولات، تصاویر قدیمی، دسته‌ها و موجودی را با نسخه قبل از migration مقایسه کنید.

## ۴. اجرای محلی Store روی نسخه آزمایشی

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Catalog__SeedDemoData = 'false'
dotnet run --project .\Store --launch-profile Store
```

مطمئن شوید فرایند از همان PowerShell اجرا می‌شود تا متغیر اتصال آزمایشی را به ارث ببرد. مسیر معمول از launch profile: https://localhost:22225. اگر مرورگر URL دیگری نشان داد از همان URL اجرا استفاده کنید. در Visual Studio که جداگانه باز شده، متغیرهای این shell لزوماً منتقل نمی‌شوند؛ بدون بررسی اتصال، Debug را شروع نکنید.

- /admin/products → محصول آزمایشی → مدیریت تصاویر
- تصویر کارت، تصاویر دیتیل و فیلم‌ها را جدا آپلود و ترتیب نمایش تعیین کنید.
- انتشار را صریحاً بزنید؛ /product/{slug} را باز کنید و فیلم را با کلیک روی بندانگشتی انتخاب کنید.
- /admin/inventory/adjust → نمونه ورود/خروج فقط روی دیتابیس آزمایشی.
- محصول را لغو انتشار/بایگانی کنید تا لینک عمومی آن دیگر قابل دسترسی نباشد.

پس از توقف برنامه، PowerShell را ببندید یا متغیرهای موقت را حذف کنید. دیتابیس اصلی، شاخه master و سرور production تغییری نکرده‌اند. برای انتقال migration به دیتابیس اصلی بعداً باید بکاپ، نتیجه بازبینی نسخه آزمایشی و تأیید جداگانه وجود داشته باشد.
