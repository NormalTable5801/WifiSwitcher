using System;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using WifiSwitcher.Models;

namespace WifiSwitcher.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public SettingsService()
    {
        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(baseDir))
        {
            baseDir = AppContext.BaseDirectory;
        }

        ConfigDirectory = Path.Combine(baseDir, "WifiSwitcher");
        Directory.CreateDirectory(ConfigDirectory);
        SettingsPath = Path.Combine(ConfigDirectory, "settings.json");
        LogPath = Path.Combine(ConfigDirectory, "switcher.log");
    }

    public string ConfigDirectory { get; }

    public string SettingsPath { get; }

    public string LogPath { get; }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(SettingsPath, Encoding.UTF8);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            return settings is null ? new AppSettings() : Normalize(settings);
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(ConfigDirectory);
        var json = JsonSerializer.Serialize(settings, JsonOptions);

        // 先写临时文件再替换，避免写入过程中断电导致配置文件损坏。
        var tempPath = SettingsPath + ".tmp";
        File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tempPath, SettingsPath, overwrite: true);
    }

    private static AppSettings Normalize(AppSettings settings)
    {
        settings.InterfaceName = string.IsNullOrWhiteSpace(settings.InterfaceName)
            ? "WLAN"
            : settings.InterfaceName.Trim();
        settings.CampusSsid = (settings.CampusSsid ?? string.Empty).Trim();
        settings.HotspotSsid = string.IsNullOrWhiteSpace(settings.HotspotSsid)
            ? "MyPhone"
            : settings.HotspotSsid.Trim();
        settings.HotspotProfile = string.IsNullOrWhiteSpace(settings.HotspotProfile)
            ? settings.HotspotSsid
            : settings.HotspotProfile.Trim();
        settings.TriggerTime = string.IsNullOrWhiteSpace(settings.TriggerTime)
            ? "23:30"
            : settings.TriggerTime.Trim();
        if (settings.ReminderMinutes < 0)
        {
            settings.ReminderMinutes = 5;
        }
        else if (settings.ReminderMinutes > 120)
        {
            settings.ReminderMinutes = 120;
        }

        settings.TimeoutSeconds = settings.TimeoutSeconds <= 0
            ? 25
            : Math.Clamp(settings.TimeoutSeconds, 5, 300);
        return settings;
    }
}