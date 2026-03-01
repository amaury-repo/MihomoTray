using System;
using System.Diagnostics;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MihomoLite
{
    // 程序入口：负责提权与单实例控制，真正的托盘逻辑在 TrayApplicationContext。
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            // TUN 模式需要管理员权限。非管理员时以 runas 重启自身，然后退出当前实例。
            if (!IsAdministrator())
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = Application.ExecutablePath,
                        Arguments = BuildArguments(Environment.GetCommandLineArgs().Skip(1)),
                        WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
                        UseShellExecute = true,
                        Verb = "runas"
                    });
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    // NativeErrorCode 1223 = 用户在 UAC 弹窗点了"取消"，属正常放弃，不提示。
                    if (ex.NativeErrorCode != 1223)
                        MessageBox.Show("Administrator elevation failed: " + ex.Message,
                            "Mihomo Lite", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return;
            }

            // 单实例锁：已有实例在运行时直接退出，避免多托盘/端口冲突。
            bool created;
            using (var mutex = new Mutex(true, @"Local\MihomoLite", out created))
            {
                if (!created)
                    return;

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApplicationContext());
            }
        }

        // 判断当前进程是否以管理员身份运行。
        private static bool IsAdministrator()
        {
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            {
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        // 把原始命令行参数重新拼装为转义后的字符串（用于 runas 重启时透传）。
        private static string BuildArguments(System.Collections.Generic.IEnumerable<string> args)
        {
            return string.Join(" ", args.Select(QuoteArgument));
        }

        // 符合 Windows 命令行解析规则的参数转义：
        // 引号前的反斜杠需成倍、内部引号需转义、结尾反斜杠需翻倍，
        // 否则重启后参数会被错误拆分。
        private static string QuoteArgument(string value)
        {
            var result = new StringBuilder();
            result.Append('"');
            int backslashes = 0;

            foreach (char ch in value ?? string.Empty)
            {
                if (ch == '\\')
                {
                    backslashes++;
                    continue;
                }

                if (ch == '"')
                {
                    result.Append('\\', backslashes * 2 + 1);
                    result.Append('"');
                    backslashes = 0;
                    continue;
                }

                if (backslashes > 0)
                {
                    result.Append('\\', backslashes);
                    backslashes = 0;
                }
                result.Append(ch);
            }

            if (backslashes > 0)
                result.Append('\\', backslashes * 2);

            result.Append('"');
            return result.ToString();
        }
    }
}
