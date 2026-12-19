using System.Text.Json;
using System.Text.Json.Serialization;
using AmbilightControl.Models;

namespace AmbilightControl.Services;

/// <summary>配置读写：%APPDATA%\AmbilightControl\config.json。</summary>
public sealed class ConfigService
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public ConfigService()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        DirectoryPath = Path.Combine(appData, "AmbilightControl");
        ConfigPath = Path.Combine(DirectoryPath, "config.json");
    }

    public string DirectoryPath { get; }

    public string ConfigPath { get; }

    public AppConfig Load()
    {
        try
        {
            if (!File.Exists(ConfigPath))
            {
                return new AppConfig();
            }

            string json = File.ReadAllText(ConfigPath);
            return JsonSerializer.Deserialize<AppConfig>(json, Options) ?? new AppConfig();
        }
        catch (Exception)
        {
            // 配置损坏时备份现场并使用默认值，避免应用启动失败。
            try
            {
                if (File.Exists(ConfigPath))
                {
                    File.Move(ConfigPath, ConfigPath + ".bad", overwrite: true);
                }
            }
            catch (IOException)
            {
                // 备份失败不影响启动。
            }

            return new AppConfig();
        }
    }

    public void Save(AppConfig config)
    {
        Directory.CreateDirectory(DirectoryPath);
        string json = JsonSerializer.Serialize(config, Options);
        string tempPath = ConfigPath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, ConfigPath, overwrite: true);
    }
}
