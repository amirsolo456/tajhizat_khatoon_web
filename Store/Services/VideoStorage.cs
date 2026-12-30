using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Store.Services;

/// <summary>Bounded local conversion of administrator-uploaded MP4/MOV to browser-safe MP4 and poster.</summary>
public sealed class VideoStorage(MediaStorage images,IConfiguration config,ILogger<VideoStorage> logger) : IVideoStorage
{
    private readonly SemaphoreSlim slot=new(1,1);
    private string Root=>Path.Combine(images.StorageRoot,"videos");
    private readonly string ffmpeg=config["Media:FfmpegPath"]??"ffmpeg";
    private readonly string ffprobe=config["Media:FfprobePath"]??"ffprobe";
    private const int MaxDuration=120;
    private const int MaxSide=4096;
    private const long MaxPixels=8_847_360;
    private sealed record Probe(int Width,int Height,double Duration,string Codec,int VideoStreams,int AudioStreams,double FrameRate);

    public async Task<StoredVideo> SaveAsync(IFormFile file,CancellationToken ct)
    {
        if(file.Length<=12||file.Length>VideoReferences.MaximumBytes)
            throw new MediaValidationException("حداکثر حجم فیلم ۶۰ مگابایت است.");
        var extension=Path.GetExtension(file.FileName).ToLowerInvariant();
        if(extension is not (".mp4" or ".mov"))
            throw new MediaValidationException("فقط فیلم MP4 یا MOV پذیرفته می‌شود.");
        if(!await slot.WaitAsync(0,ct))
            throw new MediaValidationException("یک فیلم دیگر در حال پردازش است. کمی بعد دوباره تلاش کنید.");
        var id=Guid.NewGuid().ToString("N");var work=Path.Combine(Root,"staging",id);
        try
        {
            Directory.CreateDirectory(work);
            var input=Path.Combine(work,"input"+extension);
            var encoded=Path.Combine(work,"encoded.mp4");
            var cover=Path.Combine(work,"poster.png");
            await using(var source=file.OpenReadStream())
            await using(var target=new FileStream(input,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                var buffer=new byte[81920];int n;long written=0;
                while((n=await source.ReadAsync(buffer,ct))>0)
                {
                    written+=n;if(written>VideoReferences.MaximumBytes)throw new MediaValidationException("حجم فیلم بیش از حد مجاز است.");
                    await target.WriteAsync(buffer.AsMemory(0,n),ct);
                }
            }
            // Accept ISO BMFF/QuickTime files with an actual file type box; never pass arbitrary playlists or URLs.
            await using(var header=File.OpenRead(input))
            {
                var bytes=new byte[12];
                if(await header.ReadAsync(bytes,ct)!=12||!bytes.AsSpan(4,4).SequenceEqual("ftyp"u8))
                    throw new MediaValidationException("امضای فایل MP4/MOV معتبر نیست.");
            }
            var probe=await InspectAsync(input,ct);
            if(probe.VideoStreams!=1||probe.AudioStreams>1||probe.Duration<=0||probe.Duration>MaxDuration||
                probe.Width<2||probe.Height<2||probe.Width>MaxSide||probe.Height>MaxSide||
                (long)probe.Width*probe.Height>MaxPixels||!double.IsFinite(probe.FrameRate)||probe.FrameRate<=0||probe.FrameRate>60||
                probe.Codec is not ("h264" or "hevc" or "mpeg4" or "av1" or "vp9"))
                throw new MediaValidationException("فیلم باید حداکثر ۱۲۰ ثانیه، ۶۰ فریم و ابعاد 4K یا کمتر داشته باشد.");

            // Force the local MP4 demuxer and disable external data references. Decode/re-encode the entire video,
            // drop arbitrary streams and metadata, preserve at most one audio track, and cap CPU/output.
            await RunAsync(ffmpeg,[
                "-hide_banner","-loglevel","error","-nostdin","-xerror","-max_alloc","268435456",
                "-protocol_whitelist","file,pipe","-f","mov","-enable_drefs","0","-use_absolute_path","0",
                "-threads","2","-i",input,"-map","0:V:0","-map","0:a:0?","-map_metadata","-1","-map_chapters","-1",
                "-filter_threads","1","-vf","scale=w='min(1080,iw)':h='min(1080,ih)':force_original_aspect_ratio=decrease:force_divisible_by=2,fps=30,setsar=1",
                "-c:v","libx264","-preset","fast","-crf","23","-pix_fmt","yuv420p","-threads","2",
                "-c:a","aac","-b:a","128k","-ac","2","-movflags","+faststart","-fs",VideoReferences.MaximumBytes.ToString(CultureInfo.InvariantCulture),
                "-f","mp4","-n",encoded
            ],TimeSpan.FromMinutes(3),ct);
            var output=await InspectAsync(encoded,ct);
            var size=new FileInfo(encoded).Length;
            if(output.VideoStreams!=1||output.Codec!="h264"||output.Width<2||output.Height<2||output.Width>1080||output.Height>1080||
                output.Duration<=0||output.Duration>MaxDuration+0.25||Math.Abs(output.Duration-probe.Duration)>0.75||size<=12||size>VideoReferences.MaximumBytes)
                throw new MediaValidationException("تبدیل کامل فیلم انجام نشد؛ فیلم کوتاه‌تر یا کم‌حجم‌تر را امتحان کنید.");
            await RunAsync(ffmpeg,[
                "-hide_banner","-loglevel","error","-nostdin","-xerror","-protocol_whitelist","file,pipe","-f","mov","-enable_drefs","0","-use_absolute_path","0",
                "-threads","2","-i",encoded,"-map","0:V:0","-frames:v","1","-filter_threads","1",
                "-vf","scale=w='min(400,iw)':h='min(400,ih)':force_original_aspect_ratio=decrease:force_divisible_by=2",
                "-map_metadata","-1","-c:v","png","-threads","1","-f","image2","-update","1","-n",cover
            ],TimeSpan.FromSeconds(30),ct);
            if(!File.Exists(cover)||new FileInfo(cover).Length<=8)
                throw new MediaValidationException("پیش‌نمایش فیلم ساخته نشد.");
            var reference=id+".mp4";var poster=id+"-poster.png";
            // Atomic create/move, never overwrite an existing asset, no original video retained.
            File.Move(encoded,Path.Combine(Root,reference),overwrite:false);
            try{File.Move(cover,Path.Combine(Root,poster),overwrite:false);}
            catch{File.Delete(Path.Combine(Root,reference));throw;}
            return new(reference,poster,(int)Math.Ceiling(output.Duration),output.Width,output.Height,size);
        }
        finally
        {
            try{if(Directory.Exists(work))Directory.Delete(work,true);}
            catch(IOException e){logger.LogWarning(e,"Video staging cleanup failed.");}
            catch(UnauthorizedAccessException e){logger.LogWarning(e,"Video staging cleanup failed.");}
            slot.Release();
        }
    }

    private async Task<Probe> InspectAsync(string path,CancellationToken ct)
    {
        var json=await RunAsync(ffprobe,[
            "-hide_banner","-v","error","-max_alloc","268435456","-protocol_whitelist","file,pipe",
            "-f","mov","-enable_drefs","0","-use_absolute_path","0",
            "-show_entries","format=duration:stream=codec_type,codec_name,width,height,avg_frame_rate:stream_disposition=attached_pic",
            "-of","json",path
        ],TimeSpan.FromSeconds(20),ct);
        try
        {
            using var doc=JsonDocument.Parse(json);
            var streams=doc.RootElement.GetProperty("streams").EnumerateArray().ToList();
            var videos=streams.Where(s=>s.GetProperty("codec_type").GetString()=="video"&&
                (!s.TryGetProperty("disposition",out var disposition)||!disposition.TryGetProperty("attached_pic",out var attached)||attached.GetInt32()==0)).ToList();
            if(videos.Count!=1)throw new MediaValidationException("فایل باید یک جریان تصویر معتبر داشته باشد.");
            var v=videos[0];
            var durationText=doc.RootElement.GetProperty("format").GetProperty("duration").GetString();
            if(!double.TryParse(durationText,NumberStyles.Float,CultureInfo.InvariantCulture,out var duration)||!double.IsFinite(duration))
                throw new MediaValidationException("مدت فیلم معتبر نیست.");
            var rate=v.GetProperty("avg_frame_rate").GetString()?.Split('/');
            double frameRate=0;
            if(rate is {Length:2}&&double.TryParse(rate[0],NumberStyles.Float,CultureInfo.InvariantCulture,out var n)&&
                double.TryParse(rate[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var d)&&d>0)frameRate=n/d;
            return new(v.GetProperty("width").GetInt32(),v.GetProperty("height").GetInt32(),duration,
                v.GetProperty("codec_name").GetString()??"",videos.Count,streams.Count(s=>s.GetProperty("codec_type").GetString()=="audio"),frameRate);
        }
        catch(JsonException){throw new MediaValidationException("ساختار فیلم معتبر نیست.");}
        catch(KeyNotFoundException){throw new MediaValidationException("اطلاعات فیلم ناقص است.");}
        catch(InvalidOperationException){throw new MediaValidationException("اطلاعات فیلم معتبر نیست.");}
    }

    private async Task<string> RunAsync(string executable,IReadOnlyList<string> arguments,TimeSpan timeout,CancellationToken ct)
    {
        var info=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var argument in arguments)info.ArgumentList.Add(argument);
        using var process=new Process{StartInfo=info};
        try
        {
            if(!process.Start())throw new MediaValidationException("ابزار پردازش فیلم در دسترس نیست.");
        }
        catch(System.ComponentModel.Win32Exception e)
        {
            logger.LogWarning(e,"FFmpeg/FFprobe is unavailable; configure executables.");
            throw new MediaValidationException("ابزار پردازش فیلم نصب یا تنظیم نشده است. با مدیر سامانه تماس بگیرید.");
        }
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(timeout);
        // Drain both streams concurrently, keeping only bounded diagnostics.
        static async Task<string> ReadBoundedAsync(StreamReader reader,CancellationToken token)
        {
            var text=new System.Text.StringBuilder();var buffer=new char[4096];int read;
            while((read=await reader.ReadAsync(buffer.AsMemory(),token))>0)
            {
                var remaining=64*1024-text.Length;
                if(remaining>0)text.Append(buffer,0,Math.Min(remaining,read));
            }
            return text.ToString();
        }
        var stdout=ReadBoundedAsync(process.StandardOutput,linked.Token);
        var stderr=ReadBoundedAsync(process.StandardError,linked.Token);
        try
        {
            await process.WaitForExitAsync(linked.Token);
            var result=await stdout;await stderr;
            if(process.ExitCode!=0)
            {
                logger.LogWarning("Video processing failed with exit code {ExitCode}.",process.ExitCode);
                throw new MediaValidationException("فیلم خراب، ناقص یا غیرقابل تبدیل است.");
            }
            return result;
        }
        catch(OperationCanceledException)
        {
            try{if(!process.HasExited)process.Kill(entireProcessTree:true);}catch(InvalidOperationException){}
            catch(System.ComponentModel.Win32Exception){}
            await process.WaitForExitAsync(CancellationToken.None);
            try{await Task.WhenAll(stdout,stderr);}catch(OperationCanceledException){}
            ct.ThrowIfCancellationRequested();
            throw new MediaValidationException("زمان پردازش فیلم بیش از حد مجاز است.");
        }
    }

    public FileStream? Open(string reference)
    {
        if(!VideoReferences.IsReference(reference))return null;
        try
        {
            var path=Path.Combine(Root,reference);
            if((File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)return null;
            return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        }
        catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
    }
}
