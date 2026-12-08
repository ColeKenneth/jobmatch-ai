using System.Text;
using System.Text.Json;
using JobMatchAI.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
static class PrivateResumeChecks
{
    public static async Task Run(Action<bool,string> check)
    {
        var root=Path.Combine(Path.GetTempPath(),"resume-protection-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try
        {
            var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Data:Directory",root}}).Build();
            var keys=new DirectoryInfo(Path.Combine(root,"separate-test-keys"));
            var provider=DataProtectionProvider.Create(keys);var user=Guid.NewGuid();var other=Guid.NewGuid();
            var store=new PrivateResumeStore(config,new ExternalEnvironment(),provider);var original=Encoding.UTF8.GetBytes("%PDF-1.4 PRIVATE-RESUME-CONTENT");
            using var stream=new MemoryStream(original);var file=new FormFile(stream,0,original.Length,"file","private-name.pdf");await store.Save(user,file,CancellationToken.None);
            var protectedPath=Path.Combine(root,"private-resumes",user.ToString("N")+".protected");
            check(File.Exists(protectedPath) && !Encoding.UTF8.GetString(await File.ReadAllBytesAsync(protectedPath)).Contains("PRIVATE-RESUME-CONTENT"),"Original resume is encrypted at rest");
            check(store.Get(user)!.Value.Bytes.SequenceEqual(original),"Owner resume decrypts without changing the document");
            check(store.Get(other)==null,"Another account cannot resolve an owner's resume");
            var restarted=new PrivateResumeStore(config,new ExternalEnvironment(),DataProtectionProvider.Create(keys));
            check(restarted.Get(user)!.Value.Bytes.SequenceEqual(original),"Persistent keys recover documents after service restart");
            var ciphertext=await File.ReadAllBytesAsync(protectedPath);ciphertext[^1]^=1;await File.WriteAllBytesAsync(protectedPath,ciphertext);
            check(store.Get(user)==null,"Tampered encrypted resume fails closed");
            var legacy=Guid.NewGuid();var dir=Path.Combine(root,"private-resumes");await File.WriteAllBytesAsync(Path.Combine(dir,legacy.ToString("N")+".pdf"),original);
            await File.WriteAllTextAsync(Path.Combine(dir,legacy.ToString("N")+".json"),JsonSerializer.Serialize(new {StoredName=legacy.ToString("N")+".pdf",DisplayName="legacy.pdf",ContentType="application/pdf"}));await store.MigrateLegacy();
            check(store.Get(legacy)!.Value.Bytes.SequenceEqual(original) && !File.Exists(Path.Combine(dir,legacy.ToString("N")+".pdf")) && !File.Exists(Path.Combine(dir,legacy.ToString("N")+".json")),"Existing originals migrate to encrypted storage without losing content");
            var swapped=Guid.NewGuid();File.Copy(Path.Combine(dir,legacy.ToString("N")+".protected"),Path.Combine(dir,swapped.ToString("N")+".protected"));
            check(store.Get(swapped)==null,"Encrypted documents are cryptographically bound to their owner");
        }
        finally{Directory.Delete(root,true);}
    }
}
