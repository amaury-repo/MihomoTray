using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MihomoTray
{
    // 更新结果摘要（供托盘提示展示）。
    internal sealed class UpdateSummary
    {
        public string Core { get; set; }      // 核心：Updated / Already latest / Failed

        public string Dashboard { get; set; } // 面板：Updated / Already latest / Failed
    }

    // 负责核心(mihomo)与面板(dashboard)的下载、校验与热替换。 全链路支持取消：用户点击托盘 Exit 时会取消令牌，更新流程立即中断，不再等待其完成。
    internal sealed class UpdateService
    {
        private readonly string _baseDirectory;    // 程序基目录

        private readonly string _corePath;         // 核心最终安装名（与 MihomoProcessManager 约定一致）

        private readonly string _uiPath;           // 面板目录

        private readonly MihomoProcessManager _process;

        private readonly GitHubReleaseService _releases;

        // 官方标准包解压出的可执行文件名，同时也是安装名与进程名； 唯一来源见 AppConstants.CoreExeName，改名只需改 AppConstants 一处。
        private const string CoreExeName = AppConstants.CoreExeName;

        public UpdateService(string baseDirectory, MihomoProcessManager process,
            GitHubReleaseService releases)
        {
            _baseDirectory = baseDirectory;

            // 注意：安装目标名固定为 mihomo-windows-amd64.exe， 必须与 MihomoProcessManager 的 ProcessName/路径保持一致。
            _corePath = Path.Combine(baseDirectory, CoreExeName);
            _uiPath = Path.Combine(baseDirectory, "ui");
            _process = process;
            _releases = releases;
        }

        // 依次尝试更新面板与核心；已是最新则跳过。 cancellationToken：由托盘在 Exit 时传入，用于掐断在途更新。
        public async Task<UpdateSummary> UpdateAllAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            ReleaseInfo[] releases = await _releases.GetLatestReleasesAsync();
            if (releases == null || releases.Length < 2)
                throw new InvalidOperationException("Release list is incomplete (expected Core + Dashboard).");

            // 远端已返回，退出请求可能在此期间到达：先检查一次再动本地文件。
            cancellationToken.ThrowIfCancellationRequested();

            string localCore = await _process.GetLocalVersionAsync();
            string localDashboard = VersionReader.GetDashboardVersion(
                Path.Combine(_uiPath, "index.html"));

            var result = new UpdateSummary();
            result.Dashboard = string.Equals(localDashboard, releases[1].Tag,
                StringComparison.OrdinalIgnoreCase)
                ? "Already latest"
                : await UpdateDashboardAsync(releases[1], cancellationToken) ? "Updated" : "Failed";

            result.Core = string.Equals(localCore, releases[0].Tag,
                StringComparison.OrdinalIgnoreCase)
                ? "Already latest"
                : await UpdateCoreAsync(releases[0], cancellationToken) ? "Updated" : "Failed";

            return result;
        }

        private async Task<bool> UpdateCoreAsync(ReleaseInfo release, CancellationToken cancellationToken)
        {
            string work = CreateWorkDirectory("core-update");
            string archive = Path.Combine(work, "core.zip");
            string extract = Path.Combine(work, "extract");
            string staged = null;
            string replacement = Path.Combine(_baseDirectory, "mihomo-new-" + Guid.NewGuid().ToString("N") + ".exe");
            string backup = Path.Combine(_baseDirectory, "mihomo-backup-" + Guid.NewGuid().ToString("N") + ".exe");
            bool replaced = false;
            bool existed = File.Exists(_corePath);
            bool wasRunning = _process.IsRunning();

            try
            {
                Directory.CreateDirectory(extract);
                await DownloadAsync(release.AssetUrl, archive, cancellationToken);
                ZipFile.ExtractToDirectory(archive, extract);

                // 解压是不可中断的同步调用，解压完立刻复查取消状态。
                cancellationToken.ThrowIfCancellationRequested();

                // 在解压目录中按精确名定位核心可执行文件（固定为 mihomo-windows-amd64.exe）。
                staged = FindCoreExecutable(extract);

                // 校验：真正执行 -v，输出必须含 "Mihomo"， 以拦住"因资产选错而下到非核心包"的情况。
                ProcessResult check = await ProcessRunner.RunAsync(staged, "-v", extract, 15000);
                if ((check.Output + check.Error).IndexOf("Mihomo",
                    StringComparison.OrdinalIgnoreCase) < 0)
                    throw new InvalidDataException("Downloaded Core executable failed validation.");

                File.Copy(staged, replacement, true);

                // 关键闸口：下载与校验全部完成后才触碰正在运行的核心。 若此时用户已点 Exit，则在此中断，绝不停/重启核心。
                cancellationToken.ThrowIfCancellationRequested();
                if (wasRunning)
                    await _process.StopAsync();

                if (existed)
                    File.Replace(replacement, _corePath, backup, true);
                else
                    File.Move(replacement, _corePath);

                replaced = true;

                // 已收到退出取消时不再拉起核心，避免与 Exit 的进程清扫相互打架。
                if (wasRunning && !cancellationToken.IsCancellationRequested)
                    await _process.StartAsync();

                if (File.Exists(backup)) File.Delete(backup);
                return true;
            }
            catch (Exception ex)
            {
                // 区分两类失败：用户退出导致的取消 vs 真实的更新失败。
                bool cancelled = cancellationToken.IsCancellationRequested
                    && (ex is OperationCanceledException);

                if (replaced)
                {
                    try
                    {
                        // 回滚：停掉可能已在运行的新核心，恢复旧版本，再按需重启。
                        if (wasRunning)
                            await _process.StopAsync();
                        if (existed && File.Exists(backup))
                        {
                            File.Replace(backup, _corePath, null, true);

                            // 取消退出时不再重启核心。
                            if (wasRunning && !cancelled)
                                await _process.StartAsync();
                        }
                        else if (!existed && File.Exists(_corePath))
                            File.Delete(_corePath);
                    }
                    catch (Exception rollback)
                    {
                        if (cancelled)
                            throw ex; // 退出优先：回滚失败也只把取消异常交回上层
                        throw new AggregateException("Core update and rollback both failed.", rollback);
                    }
                }

                if (cancelled)
                    throw; // 取消继续上抛，整条更新流程立即结束（不算"更新失败"）
                return false;
            }
            finally
            {
                TryDeleteFile(replacement);
                TryDeleteDirectory(work);
                if (backup != null && File.Exists(backup))
                    TryDeleteFile(backup); // 正常情况下回滚已消费掉备份，这里清理残留
            }
        }

        // 在解压目录中按精确名定位核心可执行文件。 官方标准包 mihomo-windows-amd64-{tag}.zip 解压后固定得到
        // mihomo-windows-amd64.exe， 与安装名/进程名一致，因此这里做"恰好一个"的精确匹配即可。 // 命中数 != 1 时抛异常并附目录清单，便于定位：
        // - 0 个：通常是资产选错（例如误下到 compatible 包，其内部 exe 名不同）， 该隐患已在 GitHubReleaseService 中通过锁定标准资产名规避；
        // - 多个：异常打包，同样需人工核对。 若上游真的改了命名规则，按约定直接修改 CoreExeName 常量即可。
        private static string FindCoreExecutable(string extractDir)
        {
            string[] matches = Directory.GetFiles(extractDir, CoreExeName, SearchOption.AllDirectories);
            if (matches.Length == 1) return matches[0];

            string listing = string.Join("; ", Directory
                .GetFiles(extractDir, "*", SearchOption.AllDirectories)
                .Select(Path.GetFileName));
            throw new InvalidDataException(
                "Core archive must contain exactly one " + CoreExeName
                + " (found " + matches.Length + "). Contents: " + listing);
        }

        private async Task<bool> UpdateDashboardAsync(ReleaseInfo release, CancellationToken cancellationToken)
        {
            string work = CreateWorkDirectory("dashboard-update");
            string archive = Path.Combine(work, "dashboard.tgz");
            string extract = Path.Combine(work, "extract");
            string backup = Path.Combine(_baseDirectory, "ui-backup-" + Guid.NewGuid().ToString("N"));
            bool oldMoved = false;
            bool newMoved = false;

            try
            {
                Directory.CreateDirectory(extract);
                await DownloadAsync(release.AssetUrl, archive, cancellationToken);
                await ValidateTarAsync(archive);

                // tar.exe 解包本身不支持取消；取消在解包前后的检查点生效。
                await ProcessRunner.RunAsync("tar.exe",
                    "-xzf " + ProcessRunner.Quote(archive) + " -C " + ProcessRunner.Quote(extract),
                    _baseDirectory, 120000);
                cancellationToken.ThrowIfCancellationRequested();

                string index = Path.Combine(extract, "index.html");
                if (!File.Exists(index))
                    throw new InvalidDataException("Dashboard archive has no root index.html.");

                // 版本校验：解压出的面板 index.html 中的 appVersion 必须与 release tag 一致。
                string version = VersionReader.GetDashboardVersion(index);
                if (version == "Unknown" ||
                    !string.Equals(version, release.Tag, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Dashboard version validation failed. Expected "
                        + release.Tag + ", found " + version + ".");

                // 原子替换面板目录：旧目录先改名备份，再把新目录移入。 移目录是本地瞬时操作，不受取消影响，故不再设检查点，避免留下半替换状态。
                if (Directory.Exists(_uiPath))
                {
                    Directory.Move(_uiPath, backup);
                    oldMoved = true;
                }

                Directory.Move(extract, _uiPath);
                newMoved = true;

                if (oldMoved) TryDeleteDirectory(backup);
                return true;
            }
            catch (Exception ex)
            {
                bool cancelled = cancellationToken.IsCancellationRequested
                    && (ex is OperationCanceledException);

                // 回滚：新移入失败则删掉半成品，旧备份仍在且目标缺失时移回。
                if (newMoved) TryDeleteDirectory(_uiPath);
                if (oldMoved && Directory.Exists(backup) && !Directory.Exists(_uiPath))
                    Directory.Move(backup, _uiPath);

                if (cancelled)
                    throw; // 取消继续上抛，更新流程立即结束
                return false;
            }
            finally
            {
                TryDeleteDirectory(work);

                // 若回滚未能恢复，则保留备份目录——绝不清掉上一版面板的唯一副本。
            }
        }

        // 解压前先列出 tgz 内容，拦截绝对路径 / ".." 穿越 / 盘符等不安全条目。
        private async Task ValidateTarAsync(string archive)
        {
            ProcessResult result = await ProcessRunner.RunAsync("tar.exe",
                "-tzf " + ProcessRunner.Quote(archive), _baseDirectory, 30000);
            string[] entries = result.Output.Split(new[] { '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries);

            if (entries.Length == 0)
                throw new InvalidDataException("Dashboard archive is empty.");

            foreach (string entry in entries)
            {
                string path = entry.Replace('\\', '/');
                if (path.StartsWith("/") || Regex.IsMatch(path, @"(^|/)\.\.(/|$)")
                    || Regex.IsMatch(path, @"^[A-Za-z]:"))
                    throw new InvalidDataException("Unsafe path in Dashboard archive: " + entry);
            }
        }

        // 流式下载到目标文件，完成后做最小体积校验，防止空/损坏文件。 下载全程受 cancellationToken 控制：Exit 时可立刻中断，不必等无限超时的 HttpClient 跑完。
        private static async Task DownloadAsync(string url, string destination,
            CancellationToken cancellationToken)
        {
            using (var response = await GitHubReleaseService.SharedClient.GetAsync(
                url, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
                response.EnsureSuccessStatusCode();
                using (Stream input = await response.Content.ReadAsStreamAsync())
                using (var output = new FileStream(destination, FileMode.CreateNew,
                    FileAccess.Write, FileShare.None, 81920, true))
                {
                    await input.CopyToAsync(output, 81920, cancellationToken);
                    await output.FlushAsync(cancellationToken);
                }
            }

            if (!File.Exists(destination) || new FileInfo(destination).Length < 100)
                throw new InvalidDataException("Downloaded archive is empty or too small.");
        }

        private string CreateWorkDirectory(string name)
        {
            string path = Path.Combine(_baseDirectory, name + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        // 临时文件/目录清理：尽力而为，失败静默（无日志，仅保证不影响主流程）。
        private static void TryDeleteFile(string path)
        {
            try { if (path != null && File.Exists(path)) File.Delete(path); } catch { }
        }

        private static void TryDeleteDirectory(string path)
        {
            try { if (path != null && Directory.Exists(path)) Directory.Delete(path, true); } catch { }
        }
    }

    // 读取面板 index.html 内嵌的 appVersion 作为面板本地版本号。
    internal static class VersionReader
    {
        public static string GetDashboardVersion(string file)
        {
            if (!File.Exists(file)) return "Not installed";
            try
            {
                string html = File.ReadAllText(file);
                Match match = Regex.Match(html, @"appVersion\s*:\s*""([^""]+)""");
                if (!match.Success) return "Unknown";
                string version = match.Groups[1].Value.Trim();
                return version.StartsWith("v", StringComparison.OrdinalIgnoreCase)
                    ? version : "v" + version;
            }
            catch { return "Unknown"; }
        }
    }
}