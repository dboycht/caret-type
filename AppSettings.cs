using System;
using Microsoft.Win32;

internal static class AppSettings
{
    const string RegistryPath = @"Software\CaretType";
    const string TopMostValue = "TopMost";

    internal static bool ReadTopMost()
    {
        try
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryPath))
            {
                object value = key == null ? null : key.GetValue(TopMostValue);
                return value is int && (int)value != 0;
            }
        }
        catch (Exception) { return false; }
    }

    internal static void WriteTopMost(bool value)
    {
        try
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RegistryPath))
            {
                if (key != null) key.SetValue(TopMostValue, value ? 1 : 0, RegistryValueKind.DWord);
            }
        }
        catch (Exception) { }
    }
}
