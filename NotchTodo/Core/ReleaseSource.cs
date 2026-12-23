using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace NotchTodo.Core
{
    internal sealed class ReleaseSource : IUpdateSource
    {
        public string Edition => "offline";
        const string Repo = "https://github.com/Gaojiajun141319/NotchTodo/releases/";
        static readonly HttpClient client = new HttpClient(new HttpClientHandler {
            SslProtocols = System.Security.Authentication.SslProtocols.Tls12
        }) { Timeout = TimeSpan.FromSeconds(45), MaxResponseContentBufferSize = 16777216 };

        public async Task<UpdateInfo> Latest()
        {
            string json = await client.GetStringAsync(Repo + "latest/download/update.json");
            if (json.Length > 16384) throw new InvalidDataException();
            return new JavaScriptSerializer().Deserialize<UpdateInfo>(json);
        }
        public async Task Download(UpdateInfo info, Stream target, Action<int> progress)
        {
            using (var limit = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(3)))
            using (var response = await client.GetAsync(Repo + "download/v" + info.version + "/NotchTodo.update.bin",
                HttpCompletionOption.ResponseHeadersRead, limit.Token))
            {
                response.EnsureSuccessStatusCode();
                using (var input = await response.Content.ReadAsStreamAsync())
                using (limit.Token.Register(() => input.Dispose()))
                {
                    var buffer = new byte[32768];
                    int n, total = 0;
                    while ((n = await input.ReadAsync(buffer, 0, buffer.Length, limit.Token)) != 0)
                    {
                        total += n;
                        if (total > info.bytes) throw new InvalidDataException();
                        await target.WriteAsync(buffer, 0, n, limit.Token);
                        progress(total);
                    }
                }
            }
        }
    }
}