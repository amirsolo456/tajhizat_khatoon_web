# 010-B — پایداری نشست مشتری و مدیریت در IIS

ASP.NET Core Cookie Authentication کوکی را با Data Protection محافظت می‌کند. مسیر content root به‌طور پیش‌فرض بخشی از هویت برنامه است. هنگام عوض شدن پوشه Release یا recycle، حتی اگر کوکی هفت‌روزه در مرورگر باقی باشد، کلید/هویت جدید ممکن است آن را باز نکند و ورود مجدد لازم شود. [مستند رسمی تنظیم Data Protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-10.0). علت درباره کلیدهای قبلی سرور تنها محتمل است؛ برای تشخیص، کلیدهای قبلی را چاپ نمی‌کنیم.

این مرحله عمر نشست مشتری (۷ روز persistent بدون sliding)، HttpOnly، Secure، SameSite=Lax، OTP، logout، سیاست فعال بودن مشتری و جداسازی کوکی مدیر و مشتری را تغییر نمی‌دهد. کلید محافظ نشست، سبد مهمان، antiforgery و توکن‌های محافظت‌شده در سطح میزبان پایدار می‌شود. هیچ migration لازم نیست.

## تنظیم برای سرور ویندوز تک‌ماشین
دو مقدار را در IIS application pool، خارج از فایل release و Git ذخیره کنید:

- `DataProtection__KeyRingPath=C:\Khatoon\DataProtection\Production`
- `DataProtection__ApplicationName=KhatoonEquipment.Store.Production.v1`

هویت ثابت `IIS APPPOOL\KhatoonStore` و همین نام و مسیر در همه Releaseهای آینده عیناً ثابت بمانند. کلیدها با Windows DPAPI در سطح همان ماشین رمز می‌شوند؛ ACL محدود به app pool، SYSTEM و Administrators از دسترسی سایر حساب‌های محلی جلوگیری می‌کند. [مستند رسمی رمزنگاری کلیدها در Windows](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-encryption-at-rest?view=aspnetcore-10.0). فایل‌های DPAPI ماشین مبدأ را قابل استفاده در ماشین جدید فرض نکنید.

پوشه DataProtection و فرزند Production باید از قبل وجود داشته باشند؛ ACL inheritance روی هر دو غیرفعال. مالک Admin/SYSTEM یا هویت مجاز، حساب app pool روی parent فقط Read & Execute و روی فرزند Modify با inheritance برای فایل‌های جدید؛ Admin/SYSTEM Full Control. از Everyone، Users یا IIS_IUSRS استفاده نشود. اطمینان حاصل شود سایر حساب‌ها امکان حذف/جایگزینی مسیر C:\Khatoon را ندارند. مسیر نباید زیر Releases، wwwroot، رسانه، content root، UNC، junction یا symlink باشد.

درصورت تعریف ناقص/اشتباه هر دو گزینه، مسیر غیرمجاز، ACL ناامن، XML بدون DPAPI یا شکست ذخیره/بازخوانی کلید، برنامه هنگام startup متوقف می‌شود؛ fallback موقتی یا plaintext ندارد. اگر هر دو گزینه کاملاً غایب باشند رفتار قبلی میزبان حفظ می‌شود (پایداری Release تضمین نمی‌شود). روی Linux تنظیم سفارشی فوق پذیرفته نمی‌شود. Development/Staging باید نام و پوشه مستقل همان محیط داشته باشند؛ کلید Production را به rehearsal منتقل نکنید.

## مراحل اجرای کنترل‌شده (فقط پس از تأیید سرور)
1. نسخه فعلی و IIS site/app pool/binding و تنظیمات محیطی را بدون چاپ رمزها ثبت کنید. از داده‌ها و تنظیمات سرور و مسیر قبلی نسخه پشتیبان امن داشته باشید؛ برای این مرحله دیتابیس تغییر نمی‌کند.
2. در PowerShell ادمین سرور، فایل `scripts/Initialize-PersistentSession.ps1` را ابتدا با `-WhatIf` بررسی کنید. سپس بدون switch اجرا کنید تا فقط پوشه امن و ACL ساخته شود. اگر داده قبلی/ACL ناسازگار وجود دارد، ابزار آنها را پاک یا بازنویسی نمی‌کند؛ بازبینی لازم است. XML کلید یا کوکی واقعی را باز/کپی/چاپ نکنید.
3. بسته آزموده‌شده حاوی 010-B را آماده و مسیر Release جدید را مانند روند معمول انتخاب کنید. در همان بازه نگهداری، با اجرای اسکریپت با `-ConfigureAppPool` دو تنظیم را در app pool موجود ذخیره کنید. این عمل ممکن است worker را recycle کند؛ فقط پس از اجازه و با rollback آماده. ابزار تنظیمات دیگر/رمزها/سایت‌ها را تغییر نمی‌دهد. اگر تنظیمات متعارض قبلی موجود است، متوقف می‌شود؛ web.config نیز نباید دو مقدار را override کند.
4. روی سایت HTTPS اصلی (یک دامنه ثابت) سلامت صفحه اصلی، صفحه ورود و مدیریت و log محافظت‌شده startup را بررسی کنید. فقط تعداد فایل‌های XML را بررسی کنید، نه محتوا یا شناسه/secret کلید. اگر اولین استقرار از هویت/کلید قبلی به نام جدید تغییر کند، **ممکن است یک ورود مجدد لازم شود**؛ سپس با حساب آزمایشی مالک، بستن و باز کردن مرورگر عادی، recycle و Release آزموده‌شده بعدی را بررسی کنید. تا قبل از این بررسی نگویید سرور واقعی اصلاح شده است.
5. rollback برنامه با حفظ تنظیمات و پوشه کلید؛ نسخه‌ای که این تنظیمات را نمی‌خواند ممکن است دوباره نیاز به ورود داشته باشد. کلیدهای قدیمی، فعال یا منقضی را حذف نکنید. بکاپ کلیدها فقط خصوصی، کنترل‌شده، رمزنگاری‌شده و سازگار با همان ماشین. خارج‌کردن فایل از ACL یا انتقال بین ماشین‌ها ممنوع بدون بررسی جداگانه.

## آزمون
Workflow جدید Windows با LocalDB تصادفی، برنامه واقعی منتشرشده را در دو پوشه Release مستقل و فرآیندهای جدا روی HTTPS loopback اجرا می‌کند. ticket مصنوعی فقط در harness با همان CookieAuthenticationHandler و claimهای واقعی ساخته می‌شود (هیچ OTP واقعی، endpoint تست در سایت، یا حساب واقعی). پیش‌فرض absent، تنظیم ناقص، ACL ناامن، XML plaintext، جداسازی محیط، صدور persistent/secure، restart، Release دوم، admin/customer separation، نام و ring متفاوت، انقضا، logout POST با antiforgery واقعی و حساب غیرفعال بررسی می‌شوند. اسکریپت سرور در CI فقط از نظر syntax بررسی می‌شود؛ عملیات IIS واقعی در این مرحله اجرا نشده است.
