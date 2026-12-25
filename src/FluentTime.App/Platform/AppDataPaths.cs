using System;
using System.IO;

namespace FluentTime.App.Platform;

internal static class AppDataPaths
{
    public const string DataDirEnv = "FLUENTTIME_DATA_DIR";

    public static bool IsIsolated =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DataDirEnv));

    public static string DataDir
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable(DataDirEnv);
            if (!string.IsNullOrWhiteSpace(custom))
            {
                return Path.GetFullPath(custom.Trim());
            }

            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "FluentTime");
        }
    }
}
