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

    // Real files of Notepad 11.2504 from github.com/ogmini/Notepad-State-Library (MIT, see THIRD_PARTY_NOTICES.md).
    private const string Closed = "TlAAAAFVVQEAAAMBAQFVVABoAGkAcwAgAGYAaQBsAGUAIABoAGEAcwAgAG4AZQB2AGUAcgAgAGIAZQBlAG4AIABzAGEAdgBlAGQAIABiAHUAdAAgAGgAYQBzACAAYgBlAGUAbgAgAGMAbABvAHMAZQBkACAAYQBuAGQAIABoAGEAZAAgAHQAaABlACAAdQBuAHMAYQB2AGUAZAAgAGIAdQBmAGYAZQByACAAZgBsAHUAcwBoAGUAZAABBYgA4Q==";
    private const string StillOpen = "TlAAAAEAAAEAAAMBAQEAAIEgSOIAAAFUABk3BXoBAAFoAFekVTUCAAFpAAkfHqQDAAFzAIRSzc8EAAEgAKfkH0gFAAF0AERTrqgGAAFhADRGMmwHAAFiACILSB8IAAEgAGIU8kkJAAFoAGfUHvQKAAFhAPG2320LAAFzALQihg4MAAEgAJeUVIkNAAFuAMQOH7IOAAFlAGBavKkPAAF2ADzV1IsQAAFlAL+KlUoRAAFyAIdpOGwSAAEgAEhEfWoTAAFiALdreV0UAAFlAEoKM4oVAAFlAHdqGjoWAAFuANM+uSEXAAFkABSxeBsYAAEgAAL0ZcsZAAFzAK4CQuwaAAFhAJFWSO8bAAF2AKm15ckbAQD2KaTCGgEA9+vO9RkBAPWtcKwYAQD0bxqbFwEA/zNdphcAASAAgKTyGhgAAXMAk2JrXBkAAWEA1vYyPxoAAXYAlNXMeRsAAWUAyFqkWxwAAWQAY2FJCh0AASAAyhTqux4AAWEAZNbuLx8AAW4A3i7bUCAAAWQAB7AcjSEAASAArsW/PCIAAXMAePPLeyMAAWgA7KUpUSQAAW8AEcRjhiUAAXUAnImw7SYAAWwAQCljJScAAWQAtZDAnSgAASAAo9XdTSkAAWgAphUx8CoAAWEAMHfwaSsAAXYACJRdTywAAWUA21vAzS0AASAAazVSPS4AAXUA61mB/C8AAW4Afw9j1jAAAXMAYtMPmTEAAWEAJ0dW+jIAAXYAZWSovDMAAWUAOevAnjQAAWQAktAtzzUAASAAO6WOfjYAAWIAvkrZKTcAAXUAhql0DzgAAWYAZRaiTDkAAWYAWHaL/DoAAWUANPui7zsAAXIADBgPyQ==";

    /// <summary>The question with 43000 views, 1856217, was about Notepad of Windows itself.</summary>
    [Fact]
    public void Tabs_of_Notepad_that_were_never_saved_are_read()
    {
        Assert.Equal(new NotepadText("", "This file has never been saved but has been closed and had the unsaved buffer flushed", true), NotepadTab.Parse(Convert.FromBase64String(Closed)));
        // Seventy changes, letter by letter, with corrections in between.
        Assert.Equal(new NotepadText("", "This tab has never been saved and should have unsaved buffer", true), NotepadTab.Parse(Convert.FromBase64String(StillOpen)));
    }

    /// <summary>Typed into Notepad 11.2609 on a Windows 11 25H2 of GitHub and closed without saving, December 2026.</summary>
    [Fact]
    public void A_tab_of_a_newer_Notepad_is_read()
    {
        const string real = "TlAAAAEuLgEAAAMBAQEuUwBoAG8AcABwAGkAbgBnACAAbABpAHMAdAAgAG8AZgAgAFYAbwBsAHQAbQBpAGwAawAgAGEAbgBkACAAYgByAGUAYQBkAHQAaABpAHIAZAAgAGwAaQBuAHgAZQAB2CG1Bw==";
        Assert.Equal(new NotepadText("", "Shopping list of Voltmilk and breadthird linxe", true), NotepadTab.Parse(Convert.FromBase64String(real)));
    }

    /// <summary>As the description says; the checksum covers everything behind the third byte.</summary>
    private static byte[] Tab(string path, string text, bool unsaved, params (int At, int Gone, string Added)[] changes)
    {
        static byte[] N(int v) { var b = new List<byte>(); do { b.Add((byte)(v & 127 | (v > 127 ? 128 : 0))); v >>= 7; } while (v > 0); return [.. b]; }
        static byte[] T(string s) => [.. N(s.Length), .. System.Text.Encoding.Unicode.GetBytes(s)];
        static byte[] Sum(byte[] b) { var c = new Crc32(); c.Append(b); var r = new byte[4]; System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(r, c.GetCurrentHashAsUInt32()); return [.. b, .. r]; }
        byte[] head = path.Length > 0 ? [1, .. T(path), .. N(500), 5, 1, .. new byte[] { 0x80, 0x81, 0x82, 0x83, 0x84, 0x85, 0x86, 0xED, 1 }, .. new byte[32], 0, 1] : [0, 1];
        return [(byte)'N', (byte)'P', 0, .. Sum([.. head, .. N(3), .. N(3), 1, 0, 0, 3, 1, 1, 1, .. T(text), (byte)(unsaved ? 1 : 0)]), .. changes.SelectMany(c => Sum([.. N(c.At), .. N(c.Gone), .. T(c.Added)]))];
    }

    [Fact]
    public void What_is_damaged_is_left_out_and_never_shown_wrongly()
    {
        Assert.Equal(new NotepadText(@"C:\a.txt", "old", false), NotepadTab.Parse(Tab(@"C:\a.txt", "old", false)));
        byte[] whole = Tab("", "Привет", false, (6, 0, ", мир"), (0, 1, "п"));
        Assert.Equal("привет, мир", NotepadTab.Parse(whole)!.Text);
        // Cut off in the middle of the last change, as when the PC lost its power: everything before it counts.
        Assert.Equal("Привет, мир", NotepadTab.Parse(whole.AsSpan(0, whole.Length - 3))!.Text);
        for (int i = 3; i < whole.Length; i++)
        {
            var bad = (byte[])whole.Clone();
            bad[i] ^= 0x15;
            Assert.Contains(NotepadTab.Parse(bad)?.Text, new[] { null, "Привет", "Привет, мир" });
        }
        for (int n = 0; n < whole.Length; n++) NotepadTab.Parse(whole.AsSpan(0, n)); // no length is a reason to fail
        Assert.Null(NotepadTab.Parse([(byte)'N', (byte)'P', 0, 10, 0, 1, 2, 3, 4, 5]));
    }

    [Fact]
    public void Tabs_of_Notepad_are_listed_and_saved_as_ordinary_texts()
    {
        const string tabs = @"Local\Packages\Microsoft.WindowsNotepad_8wekyb3d8bbwe\LocalState\TabState\";
        Put(tabs + "1.bin", Tab("", "\rShopping: milk?\rbread", true));
        Put(tabs + "2.bin", Tab(@"C:\Texts\list.txt", "one\rtwo", true));
        Put(tabs + "3.bin", Tab(@"C:\Texts\saved.txt", "saved", false));
        Put(tabs + "4.bin", Tab("", "", false));
        Put(tabs + "4.0.bin", [(byte)'N', (byte)'P', 1, 10, 0, 1, 2, 3, 4, 5]);
        Put(tabs + "5.bin", new byte[300]);
        var found = Drafts.Find(Roaming, Local);
        Assert.Equal(["Notepad - Shopping milk.txt", "list.txt"], found.Select(d => d.Name).Order(StringComparer.Ordinal));
        string target = System.IO.Path.Combine(_root, "Target");
        System.IO.Directory.CreateDirectory(target);
        Assert.Equal(2, Drafts.Save(found, target));
        Assert.Equal("\r\nShopping: milk?\r\nbread", System.IO.File.ReadAllText(System.IO.Path.Combine(target, "Notepad - Shopping milk.txt")));
        Assert.Equal("Notepad - con.txt", Drafts.TitleOf(new("", "con", true)));
        Assert.Equal("Notepad.txt", Drafts.TitleOf(new("", "???", true)));
    }

    /// <summary>The beginning of a document looks like the whole one, and somebody would delete the original because of it.</summary>
    [Fact]
    public void A_copy_that_breaks_off_leaves_no_stump()
    {
        Put(@"Roaming\Notepad++\backup\long.txt@2026-12-15_131721", new byte[1 << 20]);
        string target = System.IO.Path.Combine(_root, "Target");
        System.IO.Directory.CreateDirectory(target);
        var found = Drafts.Find(Roaming, Local);
        using (var other = new System.IO.FileStream(found[0].Path, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.ReadWrite))
        {
            other.Lock(600_000, 1000); // cannot be read from here on
            Assert.Equal(0, Drafts.Save(found, target));
        }
        Assert.Empty(System.IO.Directory.GetFiles(target));
        Assert.Equal(1, Drafts.Save(found, target));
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
