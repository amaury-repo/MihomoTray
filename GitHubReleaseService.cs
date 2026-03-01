using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MihomoLite
{
    // 单个 release 的选定信息：版本 tag + 目标资产下载地址。
    internal sealed class ReleaseInfo
    {
        public string Tag { get; set; }       // 版本号，如 v1.19.35
        public string AssetUrl { get; set; }  // 需要下载的资产直链
    }

    // 从 GitHub Releases 获取 mihomo 核心与 metacubexd 面板的最新版本信息。
    internal sealed class GitHubReleaseService
    {
        private const string CoreApi =
            "https://api.github.com/repos/MetaCubeX/mihomo/releases/latest";
        private const string DashboardApi =
            "https://api.github.com/repos/MetaCubeX/metacubexd/releases/latest";

        // 进程级共享 HttpClient（连接复用）。
        private static readonly HttpClient Client = CreateClient();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient();
            // 共享 client 不设超时：大体积 release 资产下载不能被此限制切断；
            // 元数据接口改用显式的 10 秒 CancellationToken 控制。
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.UserAgent.ParseAdd("MihomoLite/1.0");
            client.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            return client;
        }

        // UpdateService 依赖的约定：数组 [0]=Core，[1]=Dashboard。
        // 该顺序由下方构造显式保证，与 GitHub 返回顺序无关。
        public async Task<ReleaseInfo[]> GetLatestReleasesAsync()
        {
            // 一次用户触发的检查：不缓存、不重试；两个 GitHub 请求共用同一个 10 秒截止时间。
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
            {
                Task<ReleaseInfo> core = GetReleaseAsync(CoreApi, true, timeout.Token);
                Task<ReleaseInfo> dashboard = GetReleaseAsync(DashboardApi, false, timeout.Token);
                await Task.WhenAll(core, dashboard);
                return new[] { await core, await dashboard };
            }
        }

        // 拉取指定 release 接口并按 core/dashboard 规则挑选目标资产。
        private static async Task<ReleaseInfo> GetReleaseAsync(
            string apiUrl, bool core, CancellationToken cancellationToken)
        {
            using (HttpResponseMessage response = await Client.GetAsync(apiUrl, cancellationToken))
            {
                response.EnsureSuccessStatusCode();
                string json = await response.Content.ReadAsStringAsync();

                using (JsonDocument document = JsonDocument.Parse(json))
                {
                    JsonElement root = document.RootElement;
                    string tag = root.GetProperty("tag_name").GetString();

                    // 先校验 tag 非空再做后续处理：核心资产名拼接与返回值都依赖它，
                    // 若 tag 缺失，避免用 "mihomo-windows-amd64-.zip" 这种空版本名白跑一轮匹配。
                    if (string.IsNullOrWhiteSpace(tag))
                        throw new InvalidOperationException("GitHub release tag is missing.");

                    JsonElement assets = root.GetProperty("assets");

                    string assetUrl = null;

                    if (core)
                    {
                        // 用 tag 动态拼出标准资产名：AppConstants.CoreZipPrefix + tag + ".zip"。
                        // 前缀唯一来源见 AppConstants；该名字由构造唯一，天然排除 compatible 等变体；
                        // 若上游日后改命名规则，只需改 AppConstants 一处。
                        string expectedCoreName =
                            AppConstants.CoreZipPrefix + tag + ".zip";

                        foreach (JsonElement asset in assets.EnumerateArray())
                        {
                            string name = asset.GetProperty("name").GetString() ?? "";
                            if (name.Equals(expectedCoreName, StringComparison.OrdinalIgnoreCase))
                            {
                                assetUrl = asset.GetProperty("browser_download_url").GetString();
                                break;
                            }
                        }
                    }
                    else
                    {
                        // 面板固定取 compressed-dist.tgz。
                        foreach (JsonElement asset in assets.EnumerateArray())
                        {
                            string name = asset.GetProperty("name").GetString() ?? "";
                            if (name.Equals("compressed-dist.tgz", StringComparison.OrdinalIgnoreCase))
                            {
                                assetUrl = asset.GetProperty("browser_download_url").GetString();
                                break;
                            }
                        }
                    }

                    if (string.IsNullOrWhiteSpace(assetUrl))
                        throw new InvalidOperationException("Required release asset was not found: " + tag);

                    return new ReleaseInfo { Tag = tag, AssetUrl = assetUrl };
                }
            }
        }

        // 供下载复用的共享 HttpClient。
        public static HttpClient SharedClient { get { return Client; } }
    }
}
