using System;
using System.Diagnostics.Eventing.Reader;
using System.Runtime.Versioning;
using System.Xml.Linq;

namespace WifiSwitcher.Services;

/// <summary>
/// 从 Windows 事件日志读取当前 Wi-Fi SSID，避免调用受位置权限限制的
/// WlanQueryInterface(wlan_intf_opcode_current_connection)。
/// WLAN-AutoConfig 的事件 8001 表示连接成功（含 SSID），8003 表示断开。
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WlanEventLogReader
{
    private const string LogName = "Microsoft-Windows-WLAN-AutoConfig/Operational";
    private const string QueryText = "*[System[(EventID=8001 or EventID=8003)]]";
    private const int MaxEventsToScan = 50;

    public static string? TryGetCurrentSsid(Guid interfaceGuid)
    {
        try
        {
            var query = new EventLogQuery(LogName, PathType.LogName, QueryText)
            {
                ReverseDirection = true,
            };

            using var reader = new EventLogReader(query);
            for (var i = 0; i < MaxEventsToScan; i++)
            {
                using var record = reader.ReadEvent();
                if (record is null)
                {
                    return null;
                }

                if (record.Id is not (8001 or 8003))
                {
                    continue;
                }

                if (!TryParseEvent(record.ToXml(), out var eventInterfaceGuid, out var ssid))
                {
                    continue;
                }

                if (eventInterfaceGuid != interfaceGuid)
                {
                    continue;
                }

                // 最新一条属于该网卡的事件是断开，则当前没有连接 SSID。
                return record.Id == 8001 ? ssid : null;
            }
        }
        catch
        {
            // 事件日志被禁用、无读取权限或日志为空时按未知/未连接处理。
        }

        return null;
    }

    private static bool TryParseEvent(string xml, out Guid interfaceGuid, out string? ssid)
    {
        interfaceGuid = Guid.Empty;
        ssid = null;

        try
        {
            var document = XDocument.Parse(xml);
            string? guidText = null;

            foreach (var data in document.Descendants())
            {
                if (!string.Equals(data.Name.LocalName, "Data", StringComparison.Ordinal))
                {
                    continue;
                }

                var name = data.Attribute("Name")?.Value;
                if (string.Equals(name, "InterfaceGuid", StringComparison.OrdinalIgnoreCase))
                {
                    guidText = data.Value;
                }
                else if (string.Equals(name, "SSID", StringComparison.OrdinalIgnoreCase))
                {
                    ssid = data.Value;
                }
            }

            return Guid.TryParse(guidText, out interfaceGuid);
        }
        catch
        {
            return false;
        }
    }
}