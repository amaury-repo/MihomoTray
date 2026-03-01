using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MihomoLite
{
    // 托盘应用主逻辑：菜单、状态显示、启停/更新的并发控制与退出清理。
    internal sealed class TrayApplicationContext : ApplicationContext
    {
        private readonly NotifyIcon _tray;

        private readonly ContextMenuStrip _menu;

        private readonly MihomoProcessManager _process;

        private readonly GitHubReleaseService _releases;

        private readonly UpdateService _updates;

        // 同一时刻只允许一个耗时操作（启停/更新），避免并发重入。
        private readonly SemaphoreSlim _operationLock = new SemaphoreSlim(1, 1);

        // 退出取消令牌源：点击 Exit 时立即 Cancel，掐断在途更新的下载/校验流程。 更新方法拿到该令牌后会在各检查点抛 OperationCanceledException
        // 直接结束， 因此 Exit 完全不需要等待在途操作完成。
        private CancellationTokenSource _exitCts = new CancellationTokenSource();

        private readonly string _baseDirectory;

        private bool _exiting;

        public TrayApplicationContext()
        {
            _baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            _process = new MihomoProcessManager(_baseDirectory);
            _releases = new GitHubReleaseService();
            _updates = new UpdateService(_baseDirectory, _process, _releases);

            _menu = new ContextMenuStrip();
            _menu.Items.Add("Mihomo Lite", null, async (s, e) => await ShowStatusAsync(true));
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add("Start Mihomo", null, async (s, e) => await RunOperationAsync(StartAsync));
            _menu.Items.Add("Stop Mihomo", null, async (s, e) => await RunOperationAsync(StopAsync));
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add("Update Core + Dashboard", null, async (s, e) => await RunOperationAsync(UpdateAsync));
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add("Open Dashboard", null, (s, e) => OpenDashboard());
            _menu.Items.Add("Exit", null, async (s, e) => await ExitAsync());

            _tray = new NotifyIcon
            {
                Text = "Mihomo Lite",
                Icon = LoadIcon(),
                ContextMenuStrip = _menu,
                Visible = true
            };

            // 左键单击托盘图标：弹出状态（含远端版本检查）。
            _tray.MouseClick += async (s, e) =>
            {
                if (e.Button == MouseButtons.Left && !_exiting)
                    await ShowStatusAsync(true);
            };

            _ = InitializeAsync();
        }

        // 从内嵌资源加载托盘图标，缺失时回退到系统默认图标。
        private static Icon LoadIcon()
        {
            Stream stream = Assembly.GetExecutingAssembly()
                .GetManifestResourceStream("MihomoLite.icon.ico");
            if (stream == null)
                return SystemIcons.Application;
            using (stream)
                return new Icon(stream);
        }

        // 启动即自动拉起 Mihomo，仅展示本地状态（远端版本点击时才查）。
        private async Task InitializeAsync()
        {
            bool lockTaken = false;
            try
            {
                await _operationLock.WaitAsync();
                lockTaken = true;
                if (_exiting)
                    return;

                await _process.StartAsync();
                await ShowStatusAsync(false);
            }
            catch (Exception ex)
            {
                Notify("Mihomo startup failed", ex.Message);
            }
            finally
            {
                if (lockTaken)
                    _operationLock.Release();
            }
        }

        // 通用操作包装：抢占并发锁、禁用菜单、统一异常提示、收尾恢复。
        private async Task RunOperationAsync(Func<Task> operation)
        {
            if (_exiting)
                return;

            // WaitAsync(0)：拿不到锁说明已有操作在跑，直接提示，不排队。
            if (!await _operationLock.WaitAsync(0))
            {
                Notify("Mihomo Lite", "Another operation is already running.");
                return;
            }
            if (_exiting)
            {
                _operationLock.Release();
                return;
            }

            SetMenuEnabled(false);
            try
            {
                await operation();
            }
            catch (OperationCanceledException)
            {
                // 用户点 Exit 主动中断：静默结束，不弹"操作失败"。
            }
            catch (Exception ex)
            {
                Notify("Operation failed", ex.Message);
            }
            finally
            {
                if (!_exiting)
                    SetMenuEnabled(true);
                _operationLock.Release();
            }
        }

        private async Task StartAsync()
        {
            await _process.StartAsync();
            Notify("Mihomo", "Start command completed.");
        }

        private async Task StopAsync()
        {
            await _process.StopAsync();
            Notify("Mihomo", "Stop command completed.");
        }

        // 执行更新：把退出令牌交给更新流程，Exit 时可即刻中断。
        private async Task UpdateAsync()
        {
            UpdateSummary result = await _updates.UpdateAllAsync(_exitCts.Token);
            Notify("Update finished",
                "Core: " + result.Core + Environment.NewLine +
                "Dashboard: " + result.Dashboard);
        }

        // 显示状态气泡。checkRemote=true 时额外查询 GitHub 最新版本。
        private async Task ShowStatusAsync(bool checkRemote)
        {
            if (_exiting)
                return;

            bool running = false;
            string coreLocal = "Unknown";
            string dashboardLocal = "Unknown";
            try { running = _process.IsRunning(); } catch { }
            try { coreLocal = await _process.GetLocalVersionAsync(); } catch { }
            try
            {
                dashboardLocal = VersionReader.GetDashboardVersion(
                    Path.Combine(_baseDirectory, "ui", "index.html"));
            }
            catch { }

            // 远端查询独立于本地读取：每次点击都发一次新的 GitHub 请求。
            string coreRemote = "Not checked";
            string dashboardRemote = "Not checked";
            if (checkRemote)
            {
                try
                {
                    ReleaseInfo[] releases = await _releases.GetLatestReleasesAsync();
                    coreRemote = releases[0].Tag;
                    dashboardRemote = releases[1].Tag;
                }
                catch
                {
                    // 远端检查失败只影响本次显示，绝不停止 Mihomo 或退出托盘。
                    coreRemote = "Check failed";
                    dashboardRemote = "Check failed";
                }
            }

            if (_exiting)
                return;

            string body = "TUN: " + TunMonitor.GetStatus() +
                Environment.NewLine + "Core: " + coreLocal + " / " + coreRemote +
                Environment.NewLine + "Dashboard: " + dashboardLocal + " / " + dashboardRemote;
            Notify("Mihomo: " + (running ? "Running" : "Stopped"), body);
        }

        // 用系统默认浏览器打开本地面板。
        private void OpenDashboard()
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "http://127.0.0.1:9090/ui/",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Notify("Open Dashboard failed", ex.Message);
            }
        }

        // 退出：不做任何等待——立刻取消在途更新，随后清扫 Mihomo 进程，确认停止后关闭托盘。
        private async Task ExitAsync()
        {
            if (_exiting)
                return;

            _exiting = true;

            // 第 1 步：立刻掐断在途更新（下载/校验会在最近的检查点抛取消异常结束）。
            try { _exitCts.Cancel(); } catch { }

            // 第 2 步：只"探测"锁，绝不等待：能立刻拿到就拿，拿不到马上返回 false， 随后由 StopAsync + 兜底强杀接管进程清理。
            bool lockTaken = false;
            try { lockTaken = await _operationLock.WaitAsync(0); } catch { }

            bool allMihomoStopped = false;
            try
            {
                // StopAsync 按进程名全局清扫并等待全部同名进程退出。
                await _process.StopAsync();
                allMihomoStopped = true;
            }
            catch (Exception)
            {
                try
                {
                    // 最后兜底清扫：与托盘/资源清理相互独立。
                    for (int pass = 0; pass < 3; pass++)
                    {
                        System.Diagnostics.Process[] remaining =
                            System.Diagnostics.Process.GetProcessesByName(AppConstants.ProcessName);
                        if (remaining.Length == 0)
                            break;

                        foreach (System.Diagnostics.Process process in remaining)
                        {
                            using (process)
                            {
                                try
                                {
                                    if (!process.HasExited)
                                    {
                                        process.Kill();
                                        await Task.Run(() => process.WaitForExit(10000));
                                    }
                                }
                                catch
                                {
                                }
                            }
                        }
                    }
                    System.Diagnostics.Process[] finalRemaining =
                        System.Diagnostics.Process.GetProcessesByName(AppConstants.ProcessName);
                    if (finalRemaining.Length > 0)
                    {
                        foreach (System.Diagnostics.Process process in finalRemaining)
                            process.Dispose();
                    }
                    else
                    {
                        allMihomoStopped = true;
                    }
                }
                catch
                {
                }
            }
            finally
            {
                if (!allMihomoStopped)
                {
                    // 仍有同名进程存活时不关闭托盘，允许用户再次尝试 Exit。
                    _exiting = false;

                    // 令牌已被 Cancel，必须换一个新的，否则下次更新会立刻被判为取消。
                    ResetExitToken();
                    if (lockTaken)
                    {
                        try { _operationLock.Release(); } catch { }
                        lockTaken = false;
                    }
                    try { SetMenuEnabled(true); } catch { }
                    Notify("Exit blocked", "Could not confirm that all Mihomo processes have stopped. Please try Exit again.");
                }
                else
                {
                    // 资源释放不能被单个清理错误中断，逐项 try/catch 吞掉。
                    try { _tray.Visible = false; } catch { }
                    try { _tray.Dispose(); } catch { }
                    try { _menu.Dispose(); } catch { }
                    if (lockTaken)
                    {
                        try { _operationLock.Release(); } catch { }
                    }
                    try { _operationLock.Dispose(); } catch { }
                    try { _exitCts.Dispose(); } catch { }
                    ExitThread();
                }
            }
        }

        // Exit 未能彻底完成时重建取消令牌源，保证重试 Exit 与后续操作不受旧的取消状态影响。
        private void ResetExitToken()
        {
            try { _exitCts.Dispose(); } catch { }
            _exitCts = new CancellationTokenSource();
        }

        // 托盘气泡提示；退出过程中或图标已释放时静默忽略。
        private void Notify(string title, string message)
        {
            if (_exiting || _tray == null)
                return;

            try
            {
                _tray.BalloonTipTitle = title;
                _tray.BalloonTipText = message ?? "";
                _tray.ShowBalloonTip(3500);
            }
            catch
            {
            }
        }

        // 操作期间禁用菜单项，但保留第 0 项（标题）可点击查看状态。
        private void SetMenuEnabled(bool enabled)
        {
            foreach (ToolStripItem item in _menu.Items)
                item.Enabled = enabled;
            _menu.Items[0].Enabled = true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_tray != null) _tray.Dispose();
                if (_menu != null) _menu.Dispose();
                _operationLock.Dispose();
                try { _exitCts.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }
    }
}