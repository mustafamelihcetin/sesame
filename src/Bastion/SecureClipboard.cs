using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Bastion;

/// <summary>
/// Copies secrets so they stay out of Windows clipboard history and cloud clipboard,
/// and clears them after 20 seconds if they are still there.
/// </summary>
internal static class SecureClipboard
{
    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromSeconds(20) };
    private static string? _last;

    static SecureClipboard() => Timer.Tick += (_, _) => ClearNow();

    /// <summary>False when another app keeps the clipboard busy.</summary>
    public static bool CopySecret(string text)
    {
        var data = new DataObject();
        data.SetText(text, TextDataFormat.UnicodeText);
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[4]));
        data.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[4]));
        data.SetData("CanUploadToCloudClipboard", new MemoryStream(new byte[4]));
        try { Retry(() => Clipboard.SetDataObject(data, copy: true)); }
        catch (System.Runtime.InteropServices.COMException) { return false; }
        _last = text;
        Timer.Stop();
        Timer.Start();
        return true;
    }

    /// <summary>Clears only if the clipboard still holds what Bastion put there.</summary>
    public static void ClearNow()
    {
        Timer.Stop();
        if (_last is null) return;
        try { if (Clipboard.ContainsText() && Clipboard.GetText() == _last) Retry(Clipboard.Clear); }
        catch { /* clipboard busy: nothing more we can do */ }
        _last = null;
    }

    private static void Retry(Action a)
    {
        for (int i = 0; ; i++)
        {
            try { a(); return; }
            catch (System.Runtime.InteropServices.COMException) when (i < 10) { Thread.Sleep(50); }
        }
    }
}
