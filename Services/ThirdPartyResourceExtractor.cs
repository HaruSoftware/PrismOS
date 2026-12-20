using System.Reflection;
using System.Security.Cryptography;
using System.IO;

namespace PrismOS.Services;

public static class ThirdPartyResourceExtractor
{
    private static readonly string[] ResourceFiles =
    [
        "ThirdPartyNotices.txt",
        "PawnIO-Modules-COPYING.txt",
        "PawnIO-COPYING.txt",
        "PawnIO_setup.exe",
        "SmbusPIIX4.bin"
    ];

    public static string EnsureExtracted()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var directory = Path.Combine(appData, "PrismOS", "Resources", "ThirdParty");
        Directory.CreateDirectory(directory);

        foreach (var fileName in ResourceFiles)
        {
            ExtractIfChanged(fileName, Path.Combine(directory, fileName));
        }

        return directory;
    }

    private static void ExtractIfChanged(string fileName, string destinationPath)
    {
        var resourceName = $"PrismOS.Resources.ThirdParty.{fileName}";
        using var resource = typeof(ThirdPartyResourceExtractor).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{resourceName}' was not found.");
        var resourceHash = SHA256.HashData(resource);

        if (File.Exists(destinationPath))
        {
            using var existingFile = File.OpenRead(destinationPath);
            if (existingFile.Length == resource.Length &&
                CryptographicOperations.FixedTimeEquals(resourceHash, SHA256.HashData(existingFile)))
            {
                return;
            }
        }

        resource.Position = 0;
        using var destination = File.Create(destinationPath);
        resource.CopyTo(destination);
    }
}
