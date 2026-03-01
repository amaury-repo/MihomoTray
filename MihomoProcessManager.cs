using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace MihomoLite
{
    // 负责 Mihomo 核心进程的生命周期：启动、停止、查活、读本地版本。
    //
    // 注意进程名约定：UpdateService 安装/重命名核心二进制为 "mihomo-windows-amd64.exe"，
    // 因此这里的 ProcessName 与 _executablePath 必须与该安装名保持一致，
    // 否则启动/查活会对不上号。
    internal sealed class MihomoProcessManager
    {
        private readonly string _baseDirectory;   // 程序基目录
        private readonly string _executablePath;  // 核心可执行文件绝对路径
        private Process _ownedProcess;            // 由本实例启动并跟踪的进程
        private const string ProcessName = AppConstants.ProcessName; // 不含扩展名的进程名，单一来源见 AppConstants

        public MihomoProcessManager(string baseDirectory)
        {
            _baseDirectory = baseDirectory;
            _executablePath = Path.Combine(baseDirectory, AppConstants.CoreExeName);
        }

        // 是否已有同名进程在运行。枚举到的 Process 需及时 Dispose。
        public bool IsRunning()
        {
            Process[] processes = FindMatchingProcesses().ToArray();
            bool running = processes.Length > 0;
            foreach (Process process in processes)
                process.Dispose();
            return running;
        }

        // 通过执行 "<exe> -v" 解析本地已安装版本号。
        public async Task<string> GetLocalVersionAsync()
        {
            if (!File.Exists(_executablePath))
                return "Not installed";

            ProcessResult result = await ProcessRunner.RunAsync(
                _executablePath, "-v", _baseDirectory, 15000);

            string output = result.Output + Environment.NewLine + result.Error;
            // 仅匹配形如 "v主.次.修" 的版本号，避免误抓到输出里的仓库 URL 等字段。
            Match match = Regex.Match(output, @"(?i)\b(v\d+\.\d+(?:\.\d+)?)");
            return match.Success ? match.Groups[1].Value.Trim() : "Unknown";
        }

        // 启动核心进程；若已在运行则直接返回。启动后短暂等待，探测是否秒退。
        public async Task StartAsync()
        {
            if (!File.Exists(_executablePath))
                throw new FileNotFoundException("Mihomo executable was not found.", _executablePath);

            if (IsRunning())
                return;

            var info = new ProcessStartInfo
            {
                FileName = _executablePath,
                Arguments = "-d .",            // 工作目录作为配置/数据目录
                WorkingDirectory = _baseDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            _ownedProcess = new Process { StartInfo = info, EnableRaisingEvents = true };
            if (!_ownedProcess.Start())
                throw new InvalidOperationException("Windows could not start Mihomo.");

            // 给启动一点时间；若进程随即退出，说明配置/权限有问题，抛出退出码便于定位。
            await Task.Delay(1200);
            if (_ownedProcess.HasExited)
            {
                int code = _ownedProcess.ExitCode;
                _ownedProcess.Dispose();
                _ownedProcess = null;
                throw new InvalidOperationException("Mihomo exited during startup. Exit code: " + code);
            }
        }

        // 停止进程：多轮清扫同名进程并逐个等待其退出（不以固定延时作为"已停"的依据）。
        public async Task StopAsync()
        {
            const int maxPasses = 3;
            for (int pass = 0; pass < maxPasses; pass++)
            {
                Process[] processes = FindMatchingProcesses().ToArray();
                if (processes.Length == 0)
                    break;

                foreach (Process process in processes)
                {
                    using (process)
                    {
                        try
                        {
                            if (!process.HasExited)
                            {
                                process.Kill();
                                bool exited = await Task.Run(() => process.WaitForExit(10000));
                                if (!exited)
                                    throw new TimeoutException("Timed out waiting for Mihomo process " + process.Id + " to stop.");
                            }
                        }
                        catch (InvalidOperationException)
                        {
                            // 进程在"枚举"与"终止"之间自行退出，属正常竞争，忽略。
                        }
                    }
                }
            }

            // 最终确认：仍残留同名进程则报错，绝不谎报停止成功。
            Process[] remaining = FindMatchingProcesses().ToArray();
            if (remaining.Length > 0)
            {
                foreach (Process process in remaining) process.Dispose();
                throw new InvalidOperationException("Mihomo processes are still running after termination attempts.");
            }

            if (_ownedProcess != null)
            {
                _ownedProcess.Dispose();
                _ownedProcess = null;
            }
        }

        // 查找同名进程。本部署专用于这一个 Mihomo 实例，按进程名全局匹配；
        // 不使用 MainModule 路径判断（对提权/受保护进程可能取不到而报错）。
        private IEnumerable<Process> FindMatchingProcesses()
        {
            return Process.GetProcessesByName(ProcessName);
        }
    }
}
