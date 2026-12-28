using Volt.Windows.Recovery;

namespace Volt.Tests;

/// <summary>"Where are unsaved files?" (superuser.com/questions/1856217, 1821958, 1633885).</summary>
public sealed class DraftsTests : IDisposable
{
    private readonly string _root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "volt-drafts-" + Guid.NewGuid().ToString("N"));
    private string Roaming => System.IO.Path.Combine(_root, "Roaming");
    private string Local => System.IO.Path.Combine(_root, "Local");
    public void Dispose() { try { System.IO.Directory.Delete(_root, recursive: true); } catch (System.IO.IOException) { } }

    private void Put(string path, byte[] body)
    {
        string full = System.IO.Path.Combine(_root, path);
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllBytes(full, body);
    }
    private static readonly byte[] Zip = [0x50, 0x4B, 3, 4, 1, 2, 3], Old = [0xD0, 0xCF, 0x11, 0xE0, 1, 2, 3];

    [Fact]
    public void Copies_of_unsaved_documents_are_found_and_nothing_else()
    {
        Put(@"Local\Microsoft\Office\UnsavedFiles\Letter((Unsaved-3112)).asd", Zip);
        Put(@"Roaming\Microsoft\Word\AutoRecovery save of Report.asd", Old);
        Put(@"Roaming\Microsoft\Excel\Budget3099\Budget((Autorecovered-3099)).xlsb", Zip);
        Put(@"Roaming\Notepad++\backup\new 1@2026-12-15_131721", "note"u8.ToArray());
        Put(@"Roaming\Notepad++\backup\list.txt@2026-12-15_131721", "list"u8.ToArray());
        // Settings, templates, the mark of an open document and an empty file are no documents of the user.
        Put(@"Roaming\Microsoft\Excel\Excel15.xlb", Zip);
        Put(@"Roaming\Microsoft\Excel\XLSTART\PERSONAL.XLSB", Zip);
        Put(@"Roaming\Microsoft\Word\STARTUP\addin.docm", Zip);
        Put(@"Roaming\Microsoft\Word\~$Report.asd", Old);
        Put(@"Roaming\Microsoft\Word\empty.asd", []);
        var found = Drafts.Find(Roaming, Local);
        Assert.Equal(["AutoRecovery save of Report.doc", "Budget((Autorecovered-3099)).xlsb", "Letter((Unsaved-3112)).docx", "list.txt", "new 1.txt"], found.Select(d => d.Name).Order(StringComparer.Ordinal));
        Assert.Empty(Drafts.Find(System.IO.Path.Combine(_root, "none"), System.IO.Path.Combine(_root, "none")));
    }

    [Fact]
    public void They_are_saved_side_by_side_and_the_originals_stay()
    {
        Put(@"Roaming\Notepad++\backup\new 1@2026-12-15_131721", "first"u8.ToArray());
        Put(@"Roaming\Notepad++\backup\new 1@2026-12-16_131721", "second"u8.ToArray());
        Put(@"Target\new 1.txt", "mine"u8.ToArray());
        var found = Drafts.Find(Roaming, Local);
        // Notepad++ may hold the file open while it runs.
        using var held = new System.IO.FileStream(found[0].Path, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.ReadWrite);
        string target = System.IO.Path.Combine(_root, "Target");
        Assert.Equal(2, Drafts.Save(found, target));
        Assert.Equal(["first", "mine", "second"], System.IO.Directory.GetFiles(target).Select(System.IO.File.ReadAllText).Order(StringComparer.Ordinal));
        Assert.Equal("mine", System.IO.File.ReadAllText(System.IO.Path.Combine(target, "new 1.txt")));
        Assert.All(found, d => Assert.True(System.IO.File.Exists(d.Path)));
    }
}
