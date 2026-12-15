using System.IO;
using Microsoft.Win32;

namespace Freefall.App.Services;

public static class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Freefall";

    public static string ResolveExecutablePath()
    {
        var proc = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(proc)
            && proc.EndsWith("Freefall.exe", StringComparison.OrdinalIgnoreCase)
            && File.Exists(proc))
        {
            return proc;
        }
        return Path.Combine(AppContext.BaseDirectory, "Freefall.exe");
    }

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var val = key?.GetValue(ValueName) as string;
            return !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    public static void SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null) return;
            if (enabled)
            {
                key.SetValue(ValueName, $"\"{ResolveExecutablePath()}\"", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch { }
    }
}
