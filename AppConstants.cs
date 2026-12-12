namespace MihomoTray
{
    // 全局命名/配置的唯一来源：核心进程名、安装文件名、GitHub 资产名前缀、 面板端口、面板目录名集中于此。上游若改命名规则，只需改 CoreBaseName 一行，
    // 全项目（MihomoProcessManager / UpdateService / TrayApplicationContext / GitHubReleaseService）自动保持一致，杜绝多处硬编码漏改。
    internal static class AppConstants
    {
        // 核心二进制的根名（不含扩展名）。进程名、安装名、资产名前缀均由此派生。
        public const string CoreBaseName = "mihomo-windows-amd64";

        // 不含扩展名的进程名，供 Process.GetProcessesByName 使用。
        public const string ProcessName = CoreBaseName;

        // 安装后的核心可执行文件名（含 .exe），同时是解压标准包得到的文件名。
        public const string CoreExeName = CoreBaseName + ".exe";

        // GitHub 标准核心 zip 资产名前缀（拼接为 前缀 + tag + ".zip"）。
        public const string CoreZipPrefix = CoreBaseName + "-";
    }
}