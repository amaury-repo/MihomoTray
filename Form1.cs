using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace MihomoLite
{
    public partial class Form1 : Form
    {
        private NotifyIcon trayIcon;

        private ContextMenu trayMenu;

        private const string CoreRepoOwner = "vernesong";

        private const string CoreRepoName = "mihomo";

        private const string DashboardRepoOwner = "MetaCubeX";

        private const string DashboardRepoName = "metacubexd";

        private string CoreLocalVersion = "NULL";

        private string DashboardLocalVersion = "NULL";

        private string CoreRemoteVersion = "NULL";

        private string DashboardRemoteVersion = "NULL";

        // 使用相对路径
        private readonly string CoreExecutablePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"mihomo-windows-amd64.exe");

        private readonly string DashboardFolderPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"ui");

        private string DashboardVersionFilePath;

        private readonly string subscriptionFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"Subscription.txt");

        private readonly string configFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"config.yaml");

        public Form1()
        {
            InitializeComponent();
            this.Icon = new Icon(Assembly.GetExecutingAssembly().GetManifestResourceStream("MihomoLite.icon.ico"));
            this.Load += async (sender, e) => await InitializeAsync(); // 在 Load 事件中调用异步初始化方法
            HideForm();
        }

        // 新增的异步初始化方法
        private async Task InitializeAsync()
        {
            InitializeTrayIcon();
            await StartMihomo();
        }

        private void InitializeTrayIcon()
        {
            trayMenu = new ContextMenu();
            trayMenu.MenuItems.Add("Designed by Amaury");
            trayMenu.MenuItems.Add("-");
            trayMenu.MenuItems.Add("Start Mihomo", async (sender, e) => await StartMihomo());
            trayMenu.MenuItems.Add("Stop Mihomo", async (sender, e) => await StopMihomo());
            trayMenu.MenuItems.Add("-");
            trayMenu.MenuItems.Add("Update", async (sender, e) => await UpdateAll());
            trayMenu.MenuItems.Add("-");
            trayMenu.MenuItems.Add("Open Dashboard", OnOpenDashboard); // 添加打开 Dashboard 的菜单项
            trayMenu.MenuItems.Add("-");
            trayMenu.MenuItems.Add("Exit", OnExit);

            trayIcon = new NotifyIcon
            {
                Text = "Mihomo Lite",
                Icon = new Icon(Assembly.GetExecutingAssembly().GetManifestResourceStream("MihomoLite.icon.ico")),
                ContextMenu = trayMenu,
                Visible = true
            };

            trayIcon.MouseClick += async (sender, e) => { if (e.Button == MouseButtons.Left) await ShowMessage(); };
        }

        private void HideForm()
        {
            this.WindowState = FormWindowState.Minimized;
            this.ShowInTaskbar = false;
        }

        private async Task LoadRemoteVersions()
        {
            CoreRemoteVersion = await GetLatestVersion(CoreRepoOwner, CoreRepoName);
            DashboardRemoteVersion = await GetLatestVersion(DashboardRepoOwner, DashboardRepoName);
        }

        private void LoadLocalVersions()
        {
            CoreLocalVersion = GetLocalCoreVersion();

            // 获取以 Config- 开头且以 .js 结尾的文件名
            string dynamicFileName = Directory.GetFiles(Path.Combine(DashboardFolderPath, @"assets"), "Config-*.js")
                                               .Select(Path.GetFileName)
                                               .FirstOrDefault();

            if (dynamicFileName != null)
            {
                DashboardVersionFilePath = Path.Combine(DashboardFolderPath, @"assets", dynamicFileName);
            }
            else
            {
                MessageBox.Show("文件不存在: " + dynamicFileName, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            DashboardLocalVersion = GetLocalDashboardVersion(DashboardVersionFilePath);
        }

        private string GetLocalCoreVersion()
        {
            try
            {
                var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = CoreExecutablePath,
                        Arguments = "-v",
                        RedirectStandardOutput = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    }
                };
                process.Start();
                string output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                return Regex.Match(output, @"Mihomo Meta(.*?)windows").Groups[1].Value.Trim();
            }
            catch
            {
                return "NULL";
            }
        }

        private string GetLocalDashboardVersion(string filePath)
        {
            // 检查文件是否存在
            if (!File.Exists(filePath))
            {
                MessageBox.Show("文件不存在: " + filePath, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return "NULL";
            }

            string[] lines;
            try
            {
                // 按行读取文件内容
                lines = File.ReadAllLines(filePath);
            }
            catch (Exception ex)
            {
                MessageBox.Show("读取文件时发生错误: " + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return "NULL";
            }

            // 遍历每一行查找符合条件的版本号
            foreach (string line in lines)
            {
                // 查找引号位置
                int startIndex = line.IndexOf('`');
                while (startIndex != -1)
                {
                    // 查找当前引号后的下一个引号
                    int endIndex = line.IndexOf('`', startIndex + 1);
                    if (endIndex == -1)
                        break;

                    // 提取两个引号之间的内容
                    string content = line.Substring(startIndex + 1, endIndex - startIndex - 1);

                    // 检查内容是否符合版本号格式（包含v和.，且v在开头）
                    if (content.StartsWith("v") && content.Contains("."))
                    {
                        // 简单验证是否为数字版本（v+数字+.+数字...）
                        if (System.Text.RegularExpressions.Regex.IsMatch(content, @"^v\d+(\.\d+)+$"))
                        {
                            return content; // 找到符合条件的版本号直接返回
                        }
                    }

                    // 继续查找该行后续的引号
                    startIndex = line.IndexOf('`', endIndex + 1);
                }
            }

            // 未找到符合条件的版本号
            return "NULL";
        }

        private async Task<string> GetLatestVersion(string owner, string repo)
        {
            try
            {
                using (var client = new HttpClient())
                {
                    client.DefaultRequestHeaders.Add("User-Agent", "request");

                    // 尝试 /releases/latest
                    string latestUrl = $"https://api.github.com/repos/{owner}/{repo}/releases/latest";
                    try
                    {
                        string json = await client.GetStringAsync(latestUrl);
                        var match = Regex.Match(json, "\"tag_name\":\"([^\"]+)\"");
                        if (match.Success)
                            return match.Groups[1].Value;
                    }
                    catch (HttpRequestException ex)
                    {
                        if (!ex.Message.Contains("404"))
                            throw;
                    }

                    // 回退到 /releases
                    string allUrl = $"https://api.github.com/repos/{owner}/{repo}/releases";
                    string allJson = await client.GetStringAsync(allUrl);
                    var doc = JsonDocument.Parse(allJson);

                    if (doc.RootElement.GetArrayLength() == 0)
                        return "NULL";

                    foreach (var release in doc.RootElement.EnumerateArray())
                    {
                        string tag = release.GetProperty("tag_name").GetString() ?? "";
                        if (!tag.StartsWith("Prerelease-Alpha", StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (release.TryGetProperty("assets", out var assets))
                        {
                            foreach (var asset in assets.EnumerateArray())
                            {
                                string name = asset.GetProperty("name").GetString() ?? "";
                                string downloadUrl = asset.GetProperty("browser_download_url").GetString() ?? "";

                                // 只读取 version.txt
                                if (name.Equals("version.txt", StringComparison.OrdinalIgnoreCase))
                                {
                                    try
                                    {
                                        string versionText = await client.GetStringAsync(downloadUrl);
                                        versionText = versionText.Trim();
                                        if (!string.IsNullOrEmpty(versionText))
                                            return versionText;
                                    }
                                    catch
                                    {
                                        // 忽略读取失败
                                    }
                                }
                            }
                        }
                    }

                    return "NULL";
                }
            }
            catch
            {
                return "NULL";
            }
        }

        private async Task UpdateAll()
        {
            if (DashboardRemoteVersion != "NULL" && DashboardRemoteVersion != DashboardLocalVersion)
            {
                await DownloadAndReplaceDashboard(DashboardRepoOwner, DashboardRepoName, DashboardRemoteVersion, DashboardFolderPath, "ui.tgz");
            }

            if (CoreRemoteVersion != "NULL" && CoreRemoteVersion != CoreLocalVersion)
            {
                await DownloadAndReplaceCore(CoreRepoOwner, CoreRepoName, CoreRemoteVersion, CoreExecutablePath, "mihomo.zip");
            }
            await ShowMessage();
        }

        private async Task DownloadAndReplaceCore(string repoOwner, string repo, string version, string destinationPath, string archiveName)
        {
            string downloadUrl;

            if (version.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                // Releases
                downloadUrl = $"https://github.com/{repoOwner}/{repo}/releases/download/{version}/mihomo-windows-amd64-{version}.zip";
            }
            else
            {
                // Prerelease-Alpha
                downloadUrl = $"https://github.com/{repoOwner}/{repo}/releases/download/Prerelease-Alpha/mihomo-windows-amd64-{version}.zip";
            }
            string tempPath = Path.Combine(Path.GetTempPath(), archiveName);

            try
            {
                using (var client = new HttpClient())
                {
                    var data = await client.GetByteArrayAsync(downloadUrl);

                    // 使用 Task.Run 包装同步的 WriteAllBytes 方法
                    await Task.Run(() => File.WriteAllBytes(tempPath, data));
                }

                // 停止进程
                await StopMihomo();

                // 获取当前目录作为解压缩目标路径（不包括文件名）
                string extractPath = Path.GetDirectoryName(destinationPath); // 获取目录路径

                // 使用 PowerShell 解压缩文件
                ZipUnzip(tempPath, extractPath);

                // 删除临时文件
                File.Delete(tempPath);

                // 重启 Mihomo 进程
                await StartMihomo();
            }
            catch (Exception)
            {
                MessageBox.Show($"Core 更新失败", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async Task DownloadAndReplaceDashboard(string repoOwner, string repo, string version, string destinationPath, string archiveName)
        {
            string downloadUrl = $"https://github.com/{repoOwner}/{repo}/releases/download/{version}/compressed-dist.tgz";
            string tempPath = Path.Combine(Path.GetTempPath(), archiveName);

            try
            {
                using (var client = new HttpClient())
                {
                    var data = await client.GetByteArrayAsync(downloadUrl);

                    // 使用 Task.Run 包装同步的 WriteAllBytes 方法
                    await Task.Run(() => File.WriteAllBytes(tempPath, data));
                }

                // 删除 destinationPath 目录中的所有内容
                if (Directory.Exists(destinationPath))
                {
                    foreach (var file in Directory.GetFiles(destinationPath))
                    {
                        File.Delete(file);  // 删除文件
                    }

                    foreach (var dir in Directory.GetDirectories(destinationPath))
                    {
                        Directory.Delete(dir, true);  // 递归删除子目录
                    }
                }

                // 使用 PowerShell 解压缩文件
                TgzUnzip(tempPath, destinationPath);

                // 删除临时文件
                File.Delete(tempPath);
            }
            catch
            {
                MessageBox.Show("Dashboard更新失败。", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async Task StartMihomo()
        {
            await UpdateConfigFromSubscription();
            await StopMihomo();
            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = CoreExecutablePath, // 设置要启动的文件路径
                Arguments = "-d .", // 添加命令行参数
                UseShellExecute = false, // 不使用操作系统外壳启动
                CreateNoWindow = true // 不创建窗口
            };

            try
            {
                // 使用 PowerShell 来运行命令
                using (Process process = new Process())
                {
                    process.StartInfo = startInfo;
                    process.StartInfo.Verb = "runas"; // 以管理员权限运行
                    process.Start(); // 启动进程
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("启动 Mihomo 失败: " + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            // 等待 1 秒
            await Task.Delay(1000);
            await ShowMessage();
        }

        private async Task StopMihomo()
        {
            foreach (var process in Process.GetProcessesByName("mihomo-windows-amd64"))
            {
                process.Kill();
            }

            // 等待 1 秒
            await Task.Delay(1000);
            await ShowMessage();
        }

        private async Task ShowMessage()
        {
            // 获取当前状态
            string mihomoStatus = GetMihomoStatus();
            string tunStatus = GetTunStatus();

            LoadLocalVersions();
            if (mihomoStatus == "Running" && tunStatus == "Running")
            {
                await LoadRemoteVersions();
            }

            var message1 = $"Mihomo Status: {mihomoStatus}\n" +
                           $"Tun Status: {tunStatus}";

            var message2 = $"Core Local Version: {CoreLocalVersion}\n" +
                           $"Core Remote Version: {CoreRemoteVersion}\n" +
                           $"Dashboard Local Version: {DashboardLocalVersion}\n" +
                           $"Dashboard Remote Version: {DashboardRemoteVersion}";
            trayIcon.BalloonTipTitle = message1;
            trayIcon.BalloonTipText = message2;
            trayIcon.ShowBalloonTip(3000);
        }

        private string GetMihomoStatus()
        {
            try
            {
                var command = $"Get-Process mihomo-windows-amd64";
                var psi = new ProcessStartInfo("powershell", command)
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using (var process = Process.Start(psi))
                {
                    process.WaitForExit();
                    return process.ExitCode == 0 ? "Running" : "Stopped";
                }
            }
            catch
            {
                return "Error checking status";
            }
        }

        private string GetTunStatus()
        {
            try
            {
                var command = $"Get-NetAdapter Meta";
                var psi = new ProcessStartInfo("powershell", command)
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using (var process = Process.Start(psi))
                {
                    process.WaitForExit();
                    return process.ExitCode == 0 ? "Running" : "Stopped";
                }
            }
            catch
            {
                return "Error checking status";
            }
        }

        // 使用 PowerShell 解压缩zip
        private void ZipUnzip(string tempPath, string extractPath)
        {
            ProcessStartInfo expandInfo = new ProcessStartInfo
            {
                FileName = "powershell",
                Arguments = $"-Command \"Expand-Archive -Force '{tempPath}' '{extractPath}'\"",
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            try
            {
                using (Process expandProcess = Process.Start(expandInfo))
                {
                    expandProcess.WaitForExit(); // 等待进程完成
                    if (expandProcess.ExitCode != 0)
                    {
                        string errorOutput = expandProcess.StandardError.ReadToEnd();
                        throw new Exception($"解压失败: {errorOutput}");
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"解压缩文件时出错: {ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // 使用 PowerShell 解压缩tgz
        private void TgzUnzip(string tempPath, string extractPath)
        {
            ProcessStartInfo expandInfo = new ProcessStartInfo
            {
                FileName = "powershell",
                Arguments = $"-Command \"tar -xzf '{tempPath}' -C '{extractPath}'\"",
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            try
            {
                using (Process expandProcess = Process.Start(expandInfo))
                {
                    expandProcess.WaitForExit(); // 等待进程完成
                    if (expandProcess.ExitCode != 0)
                    {
                        string errorOutput = expandProcess.StandardError.ReadToEnd();
                        throw new Exception($"解压失败: {errorOutput}");
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"解压缩文件时出错: {ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async Task UpdateConfigFromSubscription()
        {
            // 检查订阅文件是否存在
            if (!File.Exists(subscriptionFilePath))
            {
                MessageBox.Show($"订阅文件不存在: {subscriptionFilePath}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // 读取订阅文件
            string newUrl;
            try
            {
                newUrl = (await Task.Run(() => File.ReadAllText(subscriptionFilePath))).Trim(); // 去除前后空格
            }
            catch (Exception ex)
            {
                MessageBox.Show($"读取订阅文件时出错: {ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // 检查配置文件是否存在
            if (!File.Exists(configFilePath))
            {
                MessageBox.Show($"配置文件不存在: {configFilePath}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // 读取配置文件
            string yamlContent;
            try
            {
                yamlContent = await Task.Run(() => File.ReadAllText(configFilePath));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"读取配置文件时出错: {ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // 反序列化为动态对象
            dynamic config;
            var deserializer = new DeserializerBuilder()
                .WithNamingConvention(CamelCaseNamingConvention.Instance)
                .Build();

            try
            {
                config = deserializer.Deserialize<dynamic>(yamlContent);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"反序列化配置文件时出错: {ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // 更新 proxy-providers 中的 URL
            if (config.ContainsKey("proxy-providers") && config["proxy-providers"].ContainsKey("Servers"))
            {
                config["proxy-providers"]["Servers"]["url"] = newUrl; // 更新 URL
            }
            else
            {
                MessageBox.Show("配置文件中未找到 'proxy-providers.Servers' 部分。", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // 序列化并写回文件
            var serializer = new SerializerBuilder()
                .WithNamingConvention(CamelCaseNamingConvention.Instance)
                .Build();

            try
            {
                string updatedYaml = serializer.Serialize(config);
                await Task.Run(() => File.WriteAllText(configFilePath, updatedYaml));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"写入配置文件时出错: {ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnOpenDashboard(object sender, EventArgs e)
        {
            try
            {
                string dashboardUrl = "http://127.0.0.1:9090/ui/";
                Process.Start(new ProcessStartInfo
                {
                    FileName = dashboardUrl,
                    UseShellExecute = true // 使用系统外壳来启动浏览器
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开 Dashboard 失败: " + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async void OnExit(object sender, EventArgs e)
        {
            await StopMihomo(); // 等待 StopMihomo 完成
            trayIcon.Visible = false;
            Application.Exit();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            this.Hide();
        }
    }
}