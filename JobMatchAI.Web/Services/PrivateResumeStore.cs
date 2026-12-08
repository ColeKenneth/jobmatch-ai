using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
namespace JobMatchAI.Web.Services;

public sealed class PrivateResumeStore(IConfiguration config, IWebHostEnvironment environment, IDataProtectionProvider protection)
{
    private static readonly SemaphoreSlim Gate = new(1,1);
    private IDataProtector Protector(Guid user) => protection.CreateProtector("JobMatch.PrivateResume.v1", user.ToString("N"));
    private string Root => Path.Combine(config["Data:Directory"] ?? Path.Combine(Directory.GetParent(environment.ContentRootPath)!.FullName,"Data"),"private-resumes");
    private string ProtectedPath(Guid user) => Path.Combine(Root,user.ToString("N")+".protected");
    private string Metadata(Guid user) => Path.Combine(Root,user.ToString("N")+".json");
    public bool HasResume(Guid user) => user!=Guid.Empty && File.Exists(ProtectedPath(user));
    public async Task Save(Guid user,IFormFile file,CancellationToken cancellation)
    {
        var extension=Path.GetExtension(file.FileName).ToLowerInvariant();
        if(user==Guid.Empty || file.Length is <=0 or >30L*1024*1024 || extension is not (".pdf" or ".docx"))throw new IOException("Invalid resume archive request.");
        using var output=new MemoryStream();await file.CopyToAsync(output,cancellation);
        if(output.Length>30L*1024*1024)throw new IOException("Resume too large.");
        var display=Path.GetFileName(file.FileName);if(display.Length>150)display="resume"+extension;
        await Gate.WaitAsync(cancellation);
        try{await Write(user,new ProtectedResume(display,extension==".pdf"?"application/pdf":"application/vnd.openxmlformats-officedocument.wordprocessingml.document",output.ToArray()),cancellation);DeleteLegacy(user);}
        finally{Gate.Release();}
    }
    private async Task Write(Guid user,ProtectedResume resume,CancellationToken cancellation)
    {
        Directory.CreateDirectory(Root);var target=ProtectedPath(user);var temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{await File.WriteAllBytesAsync(temp,Protector(user).Protect(JsonSerializer.SerializeToUtf8Bytes(resume)),cancellation);File.Move(temp,target,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    private void DeleteLegacy(Guid user)
    {foreach(var suffix in new[]{".json",".pdf",".docx"})File.Delete(Path.Combine(Root,user.ToString("N")+suffix));}
    public (byte[] Bytes,string Name,string Type)? Get(Guid user)
    {
        if(!HasResume(user))return null;
        try{var path=ProtectedPath(user);if(new FileInfo(path).Length>45L*1024*1024)return null;var item=JsonSerializer.Deserialize<ProtectedResume>(Protector(user).Unprotect(File.ReadAllBytes(path)));return item==null?null:(item.Bytes,item.Name,item.Type);}
        catch(Exception e) when(e is IOException or JsonException or CryptographicException){return null;}
    }
    public async Task MigrateLegacy()
    {
        if(!Directory.Exists(Root))return;
        await Gate.WaitAsync();
        try{foreach(var path in Directory.EnumerateFiles(Root,"*.json"))
        {
            if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path),"N",out var user))continue;
            if(File.Exists(ProtectedPath(user))){DeleteLegacy(user);continue;}
            var item=JsonSerializer.Deserialize<ResumeArchive>(await File.ReadAllTextAsync(path)) ?? throw new IOException("Invalid private resume metadata.");
            if(item.StoredName!=user.ToString("N")+Path.GetExtension(item.StoredName) || Path.GetExtension(item.StoredName) is not(".pdf" or ".docx"))throw new IOException("Invalid private resume path.");
            var original=Path.Combine(Root,item.StoredName);if(!File.Exists(original))continue;
            if(new FileInfo(original).Length>30L*1024*1024)throw new IOException("Private resume too large to migrate.");
            await Write(user,new ProtectedResume(item.DisplayName,item.ContentType,await File.ReadAllBytesAsync(original)),CancellationToken.None);DeleteLegacy(user);
        }}finally{Gate.Release();}
    }
    private record ProtectedResume(string Name,string Type,byte[] Bytes);
    private record ResumeArchive(string StoredName,string DisplayName,string ContentType);
}
