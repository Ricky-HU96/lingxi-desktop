using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LingxiDesk
{
    // 更新只访问桌面整理的公开发布页，不使用灵犀会话或用户凭据。
    internal sealed class DeskUpdate
    {
        internal const string Project="Ricky-HU96/lingxi-desktop";
        internal const string Repository="https://github.com/"+Project;
        const string Latest="https://api.github.com/repos/"+Project+"/releases/latest";
        internal static readonly Version Current=new Version(typeof(Program).Assembly.GetName().Version.ToString(3));
        const int Limit=64*1024*1024;
        internal Version Version;
        internal string Notes,Name,Url,Hash;
        internal int Size;

        public sealed class Release
        {
            public string tag_name { get; set; }
            public string body { get; set; }
            public bool? draft { get; set; }
            public bool? prerelease { get; set; }
            public Asset[] assets { get; set; }
        }
        public sealed class Asset
        {
            public string name { get; set; }
            public string state { get; set; }
            public string digest { get; set; }
            public string browser_download_url { get; set; }
            public long size { get; set; }
        }

        internal static DeskUpdate Parse(string json)
        {
            var r=new JavaScriptSerializer { MaxJsonLength=1048576 }.Deserialize<Release>(json);
            Version v;
            if (r==null || r.draft!=false || r.prerelease!=false ||
                !Regex.IsMatch(r.tag_name ?? "",@"\Av[0-9]+\.[0-9]+\.[0-9]+\z") ||
                !Version.TryParse(r.tag_name.Substring(1),out v) || "v"+v!=r.tag_name)
                throw new InvalidDataException("未找到可用的正式版本。");
            string name="LingxiDesk-"+v+"-x64-Setup.exe";
            string url=Repository+"/releases/download/"+r.tag_name+"/"+name;
            var files=(r.assets ?? new Asset[0]).Where(a=>a!=null && a.name==name).ToList();
            if (files.Count!=1 || files[0].state!="uploaded" || files[0].browser_download_url!=url ||
                files[0].size<=0 || files[0].size>Limit ||
                !Regex.IsMatch(files[0].digest ?? "",@"\Asha256:[0-9a-fA-F]{64}\z"))
                throw new InvalidDataException("发布页缺少完整的 64 位安装包或校验值，请稍后再试。");
            return new DeskUpdate { Version=v, Notes=(r.body ?? "").Trim(), Name=name, Url=url,
                Hash=files[0].digest.Substring(7), Size=(int)files[0].size };
        }

        static HttpClient Client(int max)
        {
            var http=new HttpClient(new HttpClientHandler { AllowAutoRedirect=false,UseCookies=false,
                UseDefaultCredentials=false, AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate })
                { Timeout=TimeSpan.FromSeconds(90),MaxResponseContentBufferSize=max };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("LingxiDesk/"+Current);
            return http;
        }

        internal static async Task<DeskUpdate> Check(CancellationToken token)
        {
            using (var http=Client(1048576))
            {
                http.Timeout=TimeSpan.FromSeconds(20);
                using (var response=await http.GetAsync(Latest,token).ConfigureAwait(false))
                {
                    if ((int)response.StatusCode==403 || (int)response.StatusCode==429)
                        throw new InvalidDataException("GitHub 暂时限制了请求，请稍后重试。");
                    response.EnsureSuccessStatusCode();
                    return Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                }
            }
        }

        internal static bool AssetHost(Uri uri)
        {
            return uri!=null && uri.IsAbsoluteUri && uri.Scheme=="https" && uri.IsDefaultPort && uri.UserInfo=="" &&
                (uri.Host=="release-assets.githubusercontent.com" || uri.Host=="objects.githubusercontent.com" ||
                 uri.Host=="github-releases.githubusercontent.com");
        }

        internal async Task<string> Download(string folder,IProgress<int> progress,CancellationToken cancel)
        {
            using (var http=Client(Limit))
            using (var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                deadline.CancelAfter(TimeSpan.FromMinutes(3));
                var token=deadline.Token;
                var uri=new Uri(Url);
                for (int i=0;i<4;i++)
                using (var response=await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false))
                {
                    if ((int)response.StatusCode>=300 && (int)response.StatusCode<400)
                    {
                        uri=response.Headers.Location;
                        if (!AssetHost(uri)) throw new InvalidDataException("下载地址不属于允许的发布服务器。");
                        continue;
                    }
                    response.EnsureSuccessStatusCode();
                    using (var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (token.Register(response.Dispose))
                        return await Receive(stream,folder,progress,token).ConfigureAwait(false);
                }
            }
            throw new InvalidDataException("下载跳转次数过多。");
        }

        internal async Task<string> Receive(Stream input,string folder,IProgress<int> progress,CancellationToken token)
        {
            string dir=Path.Combine(folder,"Updates",Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string file=Path.Combine(dir,Name);
            bool created=false;
            try
            {
                using (var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                {
                    created=true;
                    byte[] buf=new byte[65536];
                    int total=0,n,last=-1;
                    while ((n=await input.ReadAsync(buf,0,buf.Length,token).ConfigureAwait(false))>0)
                    {
                        total+=n;
                        if (total>Size) throw new InvalidDataException("安装包超过发布大小。");
                        await output.WriteAsync(buf,0,n,token).ConfigureAwait(false);
                        int percent=(int)(100L*total/Size);
                        if (progress!=null && percent!=last) progress.Report(percent);
                        last=percent;
                    }
                }
                token.ThrowIfCancellationRequested();
                using (var locked=Verify(file)) { }
                return file;
            }
            catch
            {
                if (created) Discard(file);
                throw;
            }
        }

        internal static void Discard(string file)
        {
            try { File.Delete(file); Directory.Delete(Path.GetDirectoryName(file),false); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // 运行前再核对一次，直到创建进程后才释放只读句柄。
        internal FileStream Verify(string file)
        {
            var locked=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read);
            try
            {
                using (var sha=SHA256.Create())
                    if (locked.Length!=Size || !String.Equals(BitConverter.ToString(sha.ComputeHash(locked)).Replace("-",""),Hash,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("安装包完整性校验失败，已停止更新。");
                var info=FileVersionInfo.GetVersionInfo(file);
                if ((info.ProductName!="灵犀桌面整理" && info.ProductName!="灵犀桌面管家") || info.FileDescription!=info.ProductName+"安装程序" ||
                    info.FileVersion!=Version+".0" || info.CompanyName!="Ricky-HU96")
                    throw new InvalidDataException("安装包的软件名称或版本不一致。");
                return locked;
            }
            catch { locked.Dispose(); throw; }
        }

        internal void Launch(string file)
        {
            if (Version<=Current) throw new InvalidDataException("已阻止重复更新或降级。");
            using (var locked=Verify(file))
            using (var child=Process.Start(new ProcessStartInfo(file,"--auto-update")
                { UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(file) }))
                if (child==null) throw new IOException("未能启动安装包。");
        }
    }
}
