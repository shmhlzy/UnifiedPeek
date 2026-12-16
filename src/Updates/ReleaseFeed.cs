using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TrackpadForceClick
{
    [DataContract]
    internal sealed class ReleaseFile
    {
        [DataMember(Name="name")] internal string Name { get; set; }
        [DataMember(Name="size")] internal long Size { get; set; }
        [DataMember(Name="digest")] internal string Digest { get; set; }
        [DataMember(Name="browser_download_url")] internal string Url { get; set; }

        internal string Hash { get { return Digest.Substring(7).ToUpperInvariant(); } }

        internal bool Valid(string tag)
        {
            return Size > 0 && Size <= UpdatePackage.MaxArchive && Digest != null &&
                Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && UpdatePackage.IsHash(Digest.Substring(7)) &&
                Url == ReleaseFeed.Repo + "/releases/download/" + tag + "/" + Name;
        }
    }

    [DataContract]
    internal sealed class ReleaseInfo
    {
        [DataMember(Name="tag_name")] internal string Tag { get; set; }
        [DataMember(Name="prerelease")] internal bool Preview { get; set; }
        [DataMember(Name="draft")] internal bool Draft { get; set; }
        [DataMember(Name="assets")] internal ReleaseFile[] Assets { get; set; }
        internal Version Version;
        internal ReleaseFile Full;
        internal bool Newer { get { return Version > ReleaseFeed.Current; } }
    }

    internal static class ReleaseFeed
    {
        internal const string Repo = "https://github.com/shmhlzy/UnifiedPeek";
        internal const string Latest = Repo + "/releases/latest";
        private const string Endpoint = "https://api.github.com/repos/shmhlzy/UnifiedPeek/releases/latest";
        internal const string PackageName = "UnifiedPeek_Windows_Portable.zip";
        internal static readonly Version Current = new Version(typeof(ReleaseFeed).Assembly.GetName().Version.ToString(3));

        internal static ReleaseInfo Parse(Stream stream)
        {
            var release = (ReleaseInfo)new DataContractJsonSerializer(typeof(ReleaseInfo)).ReadObject(stream);
            if (release == null || release.Draft || release.Preview || string.IsNullOrEmpty(release.Tag) ||
                release.Tag[0]!='v' || !Version.TryParse(release.Tag.Substring(1),out release.Version) ||
                release.Version.Build < 0 || release.Version.Revision >= 0 || release.Tag != "v"+release.Version)
                throw new InvalidDataException("无法确认 GitHub 正式版的版本号。");
            if (!release.Newer) return release;
            var assets = (release.Assets ?? new ReleaseFile[0]).Where(a => a != null).ToList();
            release.Full = assets.SingleOrDefault(a => a.Name==PackageName);
            if (release.Full == null || !release.Full.Valid(release.Tag))
                throw new InvalidDataException("新版尚未提供可验证的便携包。请查看发行页。");
            return release;
        }

        internal static bool Allowed(Uri url)
        {
            if (!url.IsAbsoluteUri || url.Scheme != Uri.UriSchemeHttps || !url.IsDefaultPort ||
                !string.IsNullOrEmpty(url.UserInfo)) return false;
            string host = url.IdnHost.ToLowerInvariant();
            return host=="api.github.com" || host=="github.com" || host=="release-assets.githubusercontent.com" ||
                host=="objects.githubusercontent.com" || host=="github-releases.githubusercontent.com";
        }

        private static async Task Fetch(string url, Stream output, long size, Action<long,long> progress, CancellationToken token)
        {
            using (var handler = new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false, UseDefaultCredentials=false,
                SslProtocols=System.Security.Authentication.SslProtocols.Tls12 })
            using (var client = new HttpClient(handler))
            using (var budget = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("UnifiedPeek/"+Current);
                client.DefaultRequestHeaders.Accept.ParseAdd(size==0 ? "application/vnd.github+json" : "application/octet-stream");
                budget.CancelAfter(TimeSpan.FromSeconds(size==0 ? 35 : 240));
                var link = new Uri(url);
                for (int i=0; i<5; i++)
                {
                    if (!Allowed(link)) throw new InvalidDataException("更新地址不属于受信任的 GitHub 下载域名。");
                    using (var response = await client.GetAsync(link,HttpCompletionOption.ResponseHeadersRead,budget.Token).ConfigureAwait(false))
                    {
                        var code=(int)response.StatusCode;
                        if (code>=300 && code<400 && response.Headers.Location!=null)
                        {
                            link = new Uri(link,response.Headers.Location);
                            continue;
                        }
                        if (code==403 || code==429) throw new IOException("GitHub 暂时限制了请求，请稍后再试。");
                        if (code!=200) throw new IOException("GitHub 请求未成功（HTTP "+code+"）。");
                        long maximum=size==0 ? 1024*1024 : size;
                        if (response.Content.Headers.ContentLength.GetValueOrDefault()>maximum)
                            throw new InvalidDataException("下载内容超出预期大小。");
                        using(var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using(budget.Token.Register(() => input.Dispose()))
                        {
                            var buffer=new byte[65536];
                            long total=0;
                            int n;
                            while ((n=await input.ReadAsync(buffer,0,buffer.Length,budget.Token).ConfigureAwait(false))>0)
                            {
                                if ((total+=n)>maximum) throw new InvalidDataException("下载内容超出预期大小。");
                                output.Write(buffer,0,n);
                                if (progress!=null) progress(total,size);
                            }
                            if(size>0 && total!=size)throw new InvalidDataException("下载不完整。");
                        }
                        return;
                    }
                }
                throw new IOException("更新地址重定向过多。");
            }
        }

        internal static async Task<ReleaseInfo> Check(CancellationToken token)
        {
            using (var stream=new MemoryStream())
            {
                await Fetch(Endpoint,stream,0,null,token).ConfigureAwait(false);
                stream.Position=0;
                return Parse(stream);
            }
        }

        internal static async Task Download(ReleaseFile file,string path,Action<long,long> progress,CancellationToken token)
        {
            using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                await Fetch(file.Url,output,file.Size,progress,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if(UpdatePackage.Hash(path)!=file.Hash) throw new InvalidDataException("下载校验未通过，已停止更新。");
        }
    }
}
