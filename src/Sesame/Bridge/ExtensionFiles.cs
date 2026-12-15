using System.IO;
using System.Reflection;

namespace Sesame.Bridge;

/// <summary>The Chrome extension ships inside Sesame.exe and is unpacked next to the vault for "Load unpacked".</summary>
internal static class ExtensionFiles
{
    private const string Prefix = "ext/";

    public static void Extract(string dir)
    {
        Directory.CreateDirectory(dir);
        var asm = Assembly.GetExecutingAssembly();
        foreach (string name in asm.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)))
        {
            using var src = asm.GetManifestResourceStream(name)!;
            using var dst = File.Create(Path.Combine(dir, name[Prefix.Length..]));
            src.CopyTo(dst);
        }
    }
}
