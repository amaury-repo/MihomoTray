using System;
using System.Linq;
using System.Net.NetworkInformation;

namespace MihomoLite
{
    // TUN 虚拟网卡状态监测。
    // mihomo 开启 TUN 模式后会创建一张名字包含 "Meta" 的虚拟网卡，
    // 因此通过是否存在"名字含 Meta 且状态为 Up"的网卡来判断 TUN 是否在运行。
    internal static class TunMonitor
    {
        // 返回状态字符串："Running"（运行中）/ "Stopped"（未运行）/ "Unknown"（查询异常）。
        public static string GetStatus()
        {
            try
            {
                bool up = NetworkInterface.GetAllNetworkInterfaces().Any(adapter =>
                    adapter.Name.IndexOf("Meta", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    adapter.OperationalStatus == OperationalStatus.Up);

                return up ? "Running" : "Stopped";
            }
            catch
            {
                // 枚举网卡失败时返回未知，绝不抛出，避免影响托盘主流程。
                return "Unknown";
            }
        }
    }
}
