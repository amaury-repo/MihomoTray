using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace MihomoTray
{
    // 外部进程一次执行的结果封装。
    internal sealed class ProcessResult
    {
        public int ExitCode { get; set; }   // 进程退出码
        public string Output { get; set; }   // 标准输出
        public string Error { get; set; }    // 标准错误
    }

    // 统一的进程执行工具：无窗口运行外部命令，捕获 stdout/stderr，带超时与强杀。
    internal static class ProcessRunner
    {
        // 异步运行一个外部命令。
        // fileName：可执行文件；arguments：命令行参数；
        // workingDirectory：工作目录；timeoutMilliseconds：超时（毫秒），超时后强杀并抛 TimeoutException。
        public static async Task<ProcessResult> RunAsync(
            string fileName, string arguments, string workingDirectory, int timeoutMilliseconds)
        {
            var info = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using (var process = new Process { StartInfo = info })
            {
                if (!process.Start())
                    throw new InvalidOperationException("Failed to start process: " + fileName);

                // 先把输出流挂上异步读取，避免管道写满导致进程假死（死锁）。
                Task<string> stdout = process.StandardOutput.ReadToEndAsync();
                Task<string> stderr = process.StandardError.ReadToEndAsync();

                bool exited = await Task.Run(() => process.WaitForExit(timeoutMilliseconds));
                if (!exited)
                {
                    // 超时：先强杀并等待其退出。
                    try
                    {
                        process.Kill();
                        await Task.Run(() => process.WaitForExit(5000));
                    }
                    catch { }

                    // 进程终止后再排空重定向流，避免后台读取挂在已释放的 Process 上。
                    try { await Task.WhenAll(stdout, stderr); } catch { }
                    throw new TimeoutException("Process timed out: " + fileName);
                }

                await Task.WhenAll(stdout, stderr);
                var result = new ProcessResult
                {
                    ExitCode = process.ExitCode,
                    Output = stdout.Result,
                    Error = stderr.Result
                };

                // 非 0 退出码视为失败，抛出带 stderr 的异常，交由调用方决定如何处理。
                if (result.ExitCode != 0)
                    throw new InvalidOperationException(
                        fileName + " failed with exit code " + result.ExitCode + ": " + result.Error);

                return result;
            }
        }

        // 给命令行参数加引号并转义内部引号，避免含空格/特殊字符的路径被拆词。
        public static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }
    }
}
