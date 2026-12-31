using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Runtime.Versioning;
using System.Xml;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;

namespace Store.Services;

// Explicit opt-in for single-machine Windows IIS; absent settings keep host defaults.
internal sealed class PersistentSessionKeys(DirectoryInfo directory,string applicationName)
{
    internal const string PathKey="DataProtection:KeyRingPath";
    internal const string NameKey="DataProtection:ApplicationName";
    private const string ProbePurpose="Khatoon.PersistentDataProtection.StartupProbe.v1";

    internal static PersistentSessionKeys? Configure(IServiceCollection services,IConfiguration configuration,IWebHostEnvironment environment)
    {
        var path=configuration[PathKey];var name=configuration[NameKey];
        if(path is null&&name is null)return null;
        if(!OperatingSystem.IsWindows())throw Failure("Configured persistent session keys require Windows DPAPI.");
        if(string.IsNullOrWhiteSpace(path)||string.IsNullOrWhiteSpace(name))
            throw Failure("Both key path and application name are required.");
        try
        {
            var env=environment.EnvironmentName;
            if(env is not ("Production" or "Development" or "Staging"))throw Failure("Unsupported environment.");
            var prefix="KhatoonEquipment.Store."+env+".";
            if(!name.StartsWith(prefix,StringComparison.Ordinal)||name.Length<=prefix.Length||name.Length>100||
                !name.All(c=>c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '.' or '-' or '_'))
                throw Failure("The application name must explicitly identify this environment.");
            if(!Path.IsPathFullyQualified(path)||path.Length<4||path[1]!=':'||
                !char.IsAsciiLetter(path[0])||path[2..].Contains(':')||path.Trim()!=path)
                throw Failure("Use an existing absolute path on a local fixed drive.");
            var ring=new DirectoryInfo(Path.GetFullPath(path));
            if(!string.Equals(Path.TrimEndingDirectorySeparator(path),Path.TrimEndingDirectorySeparator(ring.FullName),StringComparison.OrdinalIgnoreCase)||
                !ring.Name.Equals(env,StringComparison.OrdinalIgnoreCase)||ring.Parent is null||
                !ring.Parent.Name.Equals("DataProtection",StringComparison.OrdinalIgnoreCase)||
                new DriveInfo(Path.GetPathRoot(ring.FullName)!).DriveType!=DriveType.Fixed)
                throw Failure("Use a dedicated DataProtection directory and environment-specific child directory.");
            for(DirectoryInfo? current=ring;current is not null;current=current.Parent)
                if(!current.Exists||(current.Attributes&FileAttributes.ReparsePoint)!=0||
                    current.Name.Equals("Releases",StringComparison.OrdinalIgnoreCase)||
                    current.Name.Equals("wwwroot",StringComparison.OrdinalIgnoreCase))
                    throw Failure("Key directories must exist outside releases/web roots and may not use links.");
            var media=configuration["Media:StoragePath"];
            if(Within(ring.FullName,environment.ContentRootPath)||
                (!string.IsNullOrEmpty(environment.WebRootPath)&&Within(ring.FullName,environment.WebRootPath))||
                (!string.IsNullOrWhiteSpace(media)&&Path.IsPathFullyQualified(media)&&
                    (Within(ring.FullName,media)||Within(media,ring.FullName))))
                throw Failure("The key directory cannot be under the application, media or web root.");
            var settings=new PersistentSessionKeys(ring,name);
            settings.ValidateStorage();
            using(var probe=new FileStream(Path.Combine(ring.FullName,".probe-"+Guid.NewGuid().ToString("N")),
                FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose)){}
            services.AddDataProtection().SetApplicationName(name).PersistKeysToFileSystem(ring)
                .ProtectKeysWithDpapi(protectToLocalMachine:true);
            return settings;
        }
        catch(InvalidOperationException failure) when(failure.Message.StartsWith("Persistent session keys:",StringComparison.Ordinal)){throw;}
        catch(Exception ex) when(ex is ArgumentException or IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException)
        {throw Failure("Key storage validation failed. Check path and restricted Windows permissions.");}
    }

    private static bool Within(string path,string parent)
    {
        if(string.IsNullOrWhiteSpace(parent))return false;
        var relative=Path.GetRelativePath(Path.GetFullPath(parent),path);
        return relative=="."||(!Path.IsPathRooted(relative)&&relative!=".."&&
            !relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)&&
            !relative.StartsWith(".."+Path.AltDirectorySeparatorChar,StringComparison.Ordinal));
    }

    [SupportedOSPlatform("windows")]
    private void ValidateStorage()
    {
        using var identity=WindowsIdentity.GetCurrent();
        var user=identity.User??throw Failure("Windows worker identity could not be determined.");
        var allowed=new HashSet<SecurityIdentifier>{user,new(WellKnownSidType.BuiltinAdministratorsSid,null),new(WellKnownSidType.LocalSystemSid,null)};
        ValidateAcl(directory.Parent!.GetAccessControl(AccessControlSections.Access|AccessControlSections.Owner),allowed,true);
        ValidateAcl(directory.GetAccessControl(AccessControlSections.Access|AccessControlSections.Owner),allowed,true);
        foreach(var entry in directory.EnumerateFileSystemInfos().ToArray())
        {
            if((entry.Attributes&FileAttributes.ReparsePoint)!=0||entry is not FileInfo file)
                throw Failure("Unexpected directory or link in the key ring.");
            // Temp files from overlapped recycle are not key XML. Their parent ACL is restricted.
            if(!file.Extension.Equals(".xml",StringComparison.OrdinalIgnoreCase))continue;
            ValidateAcl(file.GetAccessControl(AccessControlSections.Access|AccessControlSections.Owner),allowed,false);
            ValidateXml(file);
        }
    }

    [SupportedOSPlatform("windows")]
    private static void ValidateAcl(FileSystemSecurity acl,HashSet<SecurityIdentifier> allowed,bool requireProtected)
    {
        if(requireProtected&&!acl.AreAccessRulesProtected)
            throw Failure("Dedicated data protection directories must disable ACL inheritance.");
        if(acl.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner||!allowed.Contains(owner))
            throw Failure("Key storage owner is not a trusted identity.");
        var rules=acl.GetAccessRules(true,true,typeof(SecurityIdentifier));
        if(rules.Count==0||rules.Cast<FileSystemAccessRule>().Any(rule=>rule.AccessControlType==AccessControlType.Allow&&
            (rule.IdentityReference is not SecurityIdentifier sid||!allowed.Contains(sid))))
            throw Failure("Key storage grants access to an unexpected Windows identity.");
    }

    private static void ValidateXml(FileInfo file)
    {
        try
        {
            if(file.Length>256*1024)throw Failure("Unexpected key ring XML size.");
            using var stream=file.Open(FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            using var reader=XmlReader.Create(stream,new XmlReaderSettings
                {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=256*1024});
            var root=XDocument.Load(reader).Root;
            if(root?.Name.LocalName=="revocation"&&file.Name.StartsWith("revocation-",StringComparison.OrdinalIgnoreCase))return;
            if(root?.Name.LocalName!="key"||!file.Name.StartsWith("key-",StringComparison.OrdinalIgnoreCase)||
                root.Descendants().Any(e=>e.Name.LocalName=="masterKey"))
                throw Failure("Unexpected or unencrypted key XML. Do not copy an old ring blindly.");
            var encrypted=root.Descendants().Where(e=>e.Name.LocalName=="encryptedSecret").ToArray();
            if(encrypted.Length!=1||
                !((string?)encrypted[0].Attribute("decryptorType")??"").StartsWith(
                    "Microsoft.AspNetCore.DataProtection.XmlEncryption.DpapiXmlDecryptor, Microsoft.AspNetCore.DataProtection,",StringComparison.Ordinal))
                throw Failure("Existing persistent keys must be encrypted with Windows DPAPI.");
        }
        catch(XmlException){throw Failure("Invalid key ring XML.");}
    }

    internal void VerifyPersistence(IServiceProvider services)
    {
        if(!OperatingSystem.IsWindows())throw Failure("Configured persistent session keys require Windows DPAPI.");
        try
        {
            ValidateStorage();
            // Fail before generating a replacement if existing non-revoked keys cannot decrypt.
            foreach(var key in services.GetRequiredService<Microsoft.AspNetCore.DataProtection.KeyManagement.IKeyManager>().GetAllKeys())
                if(!key.IsRevoked&&key.CreateEncryptor() is null)throw Failure("An existing key cannot be decrypted.");
            var data=RandomNumberGenerator.GetBytes(32);
            var protector=services.GetRequiredService<IDataProtectionProvider>().CreateProtector(ProbePurpose);
            var protectedData=protector.Protect(data);
            // Independent, read-only key provider catches ephemeral fallback or an inaccessible ring.
            var reader=DataProtectionProvider.Create(directory,builder=>builder.SetApplicationName(applicationName)
                .DisableAutomaticKeyGeneration().ProtectKeysWithDpapi(protectToLocalMachine:true));
            var roundtrip=reader.CreateProtector(ProbePurpose).Unprotect(protectedData);
            if(!CryptographicOperations.FixedTimeEquals(data,roundtrip)||!directory.EnumerateFiles("key-*.xml").Any())
                throw Failure("The configured key ring is not durable.");
            ValidateStorage();
        }
        catch(InvalidOperationException failure) when(failure.Message.StartsWith("Persistent session keys:",StringComparison.Ordinal)){throw;}
        catch(Exception ex) when(ex is ArgumentException or IOException or UnauthorizedAccessException or CryptographicException or System.Security.SecurityException or InvalidOperationException)
        {throw Failure("Persistent key verification failed. Check DPAPI machine and key-store permissions.");}
    }

    private static InvalidOperationException Failure(string reason)=>new("Persistent session keys: "+reason);
}
