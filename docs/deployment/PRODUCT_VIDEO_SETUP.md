# Product video installation and safe schema update

This extension preserves the user's existing ProductImages table and references. The only new table is dbo.ProductVideos, added by EF migration 20261230181300_AddProductVideos. The migration is additive and uses the existing Products primary key. Do not copy DB backups into Git or use Down (it drops the new video table). Existing source database is not modified by the feature branch.

## Host configuration

On Windows x64, the verified WinGet identifier Gyan.FFmpeg installs both executables (restart Visual Studio/PowerShell after installation to refresh PATH):

```powershell
winget install --id Gyan.FFmpeg --exact
ffmpeg -version
ffprobe -version
```

Install up-to-date trusted FFmpeg and FFprobe builds with H.264 libx264 and AAC support from the OS package manager or the official FFmpeg download references (https://ffmpeg.org/download.html). The app calls the standalone executables; it does not redistribute FFmpeg. Review the license of the chosen distribution; builds with libx264 are GPL. Run the application as a restricted service account and keep FFmpeg patched. The tool must have read/write access only to the intended media/staging directory, never privileged access. FFmpeg/FFprobe are approved external runtime requirements.

Set an absolute persistent Media:StoragePath outside the repository, webroot, publish and bin folders. Video files live in its videos subdirectory. Configure full executable paths if not on the host's PATH.

Example for PowerShell development (adjust both paths to the actual trusted installation):

```powershell
$env:Media__StoragePath = 'D:\KhatoonMedia'
$env:Media__FfmpegPath = 'C:\ffmpeg\bin\ffmpeg.exe'
$env:Media__FfprobePath = 'C:\ffmpeg\bin\ffprobe.exe'
& $env:Media__FfmpegPath -version
& $env:Media__FfprobePath -version
```

On Linux the usual paths are /usr/bin/ffmpeg and /usr/bin/ffprobe. If paths are omitted the executable names are resolved using the application process PATH. Configure ASP.NET hosting/reverse-proxy upload limit for the authorized video POST only (60 MiB plus 128 KiB overhead), and allow the bounded conversion request timeout (3 minutes plus probe/poster overhead); IIS request filtering or a reverse proxy may otherwise reject uploads over its default limit. Images retain their existing separate limits. Do not set unlimited upload size or expose staging/static directories.

## Safe database rehearsal

The supplied source schema report had the two original migration rows, 202603010001_InitialCatalog and 202603240001_AddAdminIdentity. The feature branch includes the previously reviewed ReconcileCatalogSchema migration and the new AddProductVideos migration. The application's guard refuses to automatically migrate an existing database with pending migrations. Do not bypass it on the production/original database.

1. Back up the current SQL Server DB, and restore to a separate test name (and use a distinct persistent media directory).
2. In the solution root, using the .NET 10 SDK and the compatible dotnet-ef 10.0.16 tool, generate the idempotent script for inspection:
   ```powershell
   $env:ASPNETCORE_ENVIRONMENT = "Production"
   dotnet ef migrations script --idempotent --project Store --startup-project Store --output KhatoonReviewedMigrations.sql
   Remove-Item Env:ASPNETCORE_ENVIRONMENT
   ```
3. Inspect the migration history, the reconcile step if pending, and the ProductVideos create-table/FK/index step. Apply only to the confirmed restored test DB (e.g. select that DB explicitly in SSMS and execute the reviewed script). Verify migration history, existing row counts, product URLs and administrator access. Never run against the original without the owner's explicit approval and backup.
4. Configure the application to use that restored database through development user secrets and the separate media folder, then run Store. Do not set Database:ApplyPendingMigrations on an unidentified DB.

The integration workflow rehearses the initial two migrations and isolated upgrade with the real SQL Server engine and fingerprints pre-existing rows including ProductImages. Do not treat that test as authorization to change production.

## Manual acceptance

Create or edit a product, choose **مدیریت تصاویر**, upload a card image only, several detail photos separately, and a short MP4 or MOV video with meaningful title/order. The three media sections share a page. From the public product detail, select the poster thumbnail and seek in the video using native playback. Verify the list card only shows the card image; unpublish the product to see that public media files cannot be accessed. Browser/server access and backups must include the same persistent media storage.

Video cap: 60 MiB input/output, 120 seconds, max 4096 pixels per side / 8.85 megapixels and 60fps; output maximum edge 1080, 30fps. Only one conversion per app process at once; no real source video is retained. The poster/converted movie are persisted outside Git. Archived/replaced/unreferenced assets are unavailable through the app; reconcile orphans offline only after backup, not by deleting files in active database transactions.
