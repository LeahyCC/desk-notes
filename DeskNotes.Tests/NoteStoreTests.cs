namespace DeskNotes.Tests;

public sealed class NoteStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "desknotes-tests", Guid.NewGuid().ToString("N"));

    public NoteStoreTests() => NoteStore.SetRoot(_root);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // The locked-file test can still be holding the file. The next run uses a new folder.
        }
    }

    [Fact]
    public void Save_and_load_round_trip()
    {
        var note = new Note
        {
            Text = "hello",
            X = -40,
            Y = 80,
            W = 300,
            H = 120,
            Color = "#1E2A36",
            FontSize = 18.5,
            Z = ZMode.OnDesktop,
            ClickThrough = true,
            Locked = true,
            Opacity = 30,
        };
        note.OtherFrontmatter.Add("tags: [a, b]");

        NoteStore.Save(note);
        var loaded = Only();

        Assert.Equal(note.Id, loaded.Id);
        Assert.Equal("hello", loaded.Text);
        Assert.Equal(-40, loaded.X);
        Assert.Equal(80, loaded.Y);
        Assert.Equal(300, loaded.W);
        Assert.Equal(120, loaded.H);
        Assert.Equal("#1E2A36", loaded.Color);
        Assert.Equal(18.5, loaded.FontSize);
        Assert.Equal(ZMode.OnDesktop, loaded.Z);
        Assert.True(loaded.ClickThrough);
        Assert.True(loaded.Locked);
        Assert.Equal(30, loaded.Opacity);
        Assert.Equal(new[] { "tags: [a, b]" }, loaded.OtherFrontmatter);

        NoteStore.Save(loaded);
        Assert.Equal(new[] { "tags: [a, b]" }, Only().OtherFrontmatter);
    }

    [Fact]
    public void Save_uses_line_feeds()
    {
        var note = new Note { Text = "a\r\nb" };
        NoteStore.Save(note);

        var raw = File.ReadAllText(Path.Combine(NoteStore.NotesDir, note.Id + ".md"));
        Assert.DoesNotContain("\r", raw);
        Assert.Equal("a\nb", Only().Text);
    }

    [Fact]
    public void Unclosed_frontmatter_stays_text()
    {
        Write("plain", "---\nhello\n");
        Assert.Equal("---\nhello\n", Only().Text);
    }

    [Fact]
    public void Quoted_colour_and_unknown_keys_load()
    {
        Write("obs", "---\ncolor: \"#FFFFFF\"\nz: ondesktop\ntags: [a]\n---\nhi");

        var note = Only();
        Assert.Equal("#FFFFFF", note.Color);
        Assert.Equal(ZMode.OnDesktop, note.Z);
        Assert.Equal(new[] { "tags: [a]" }, note.OtherFrontmatter);
        Assert.Equal("hi", note.Text);
        Assert.Equal(55, note.Opacity);
        Assert.False(note.ClickThrough);
        Assert.False(note.Locked);
    }

    [Fact]
    public void Bad_numbers_fall_back()
    {
        Write("bad", "---\nx: NaN\nw: Infinity\nopacity: 200\nz: sideways\n---\n");

        var note = Only();
        Assert.Equal(120, note.X);
        Assert.Equal(260, note.W);
        Assert.Equal(100, note.Opacity);
        Assert.Equal(ZMode.Normal, note.Z);
    }

    [Fact]
    public void Opacity_below_zero_clamps()
    {
        Write("dim", "---\nopacity: -5\n---\n");
        Assert.Equal(0, Only().Opacity);
    }

    [Fact]
    public void Trash_removes_the_note_from_the_folder()
    {
        var note = new Note { Text = "gone" };
        NoteStore.Save(note);
        NoteStore.Trash(note);

        Assert.Empty(NoteStore.LoadAll());
        var trashed = Directory.GetFiles(NoteStore.TrashDir, "*.md");
        var file = Assert.Single(trashed);
        Assert.Contains("gone", File.ReadAllText(file));
    }

    [Fact]
    public void A_locked_file_is_logged_and_the_rest_load()
    {
        var good = new Note { Text = "ok" };
        NoteStore.Save(good);
        var bad = Path.Combine(NoteStore.NotesDir, "locked.md");
        using (new FileStream(bad, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            var loaded = NoteStore.LoadAll();
            var note = Assert.Single(loaded);
            Assert.Equal("ok", note.Text);
            Assert.Contains("locked.md", File.ReadAllText(Path.Combine(NoteStore.Root, "error.log")));
        }
    }

    [Fact]
    public void Moving_a_note_keeps_text_added_in_another_editor()
    {
        NoteStore.Save(new Note { Text = "original" });
        var note = Only();
        EditOutside(note, "original", "original\nadded in Obsidian");

        note.X = 500; // the user drags the note
        var textChanged = NoteStore.Save(note);

        var saved = Only();
        Assert.Equal("original\nadded in Obsidian", saved.Text);
        Assert.Equal(500, saved.X);
        Assert.True(textChanged);
        Assert.Equal("original\nadded in Obsidian", note.Text);
        Assert.False(Directory.Exists(NoteStore.TrashDir));
    }

    [Fact]
    public void Text_changed_in_both_places_keeps_both()
    {
        NoteStore.Save(new Note { Text = "original" });
        var note = Only();
        EditOutside(note, "original", "theirs");

        note.Text = "ours";
        Assert.False(NoteStore.Save(note));

        Assert.Equal("ours", Only().Text);
        var copy = Assert.Single(Directory.GetFiles(NoteStore.TrashDir, $"{note.Id}-conflict-*.md"));
        Assert.EndsWith("theirs", File.ReadAllText(copy));
    }

    [Fact]
    public void Enter_typed_in_the_note_is_not_a_conflict()
    {
        // The TextBox types CRLF; the file holds LF. That alone must not count as a change in DeskNotes.
        var note = new Note { Text = "a\r\nb" };
        NoteStore.Save(note);
        EditOutside(note, "a\nb", "a\nb\nc");

        note.Y = 300;
        NoteStore.Save(note);

        Assert.Equal("a\nb\nc", Only().Text);
        Assert.False(Directory.Exists(NoteStore.TrashDir));
    }

    [Fact]
    public void Absorb_picks_up_an_outside_edit_and_new_tags_without_saving()
    {
        NoteStore.Save(new Note { Text = "original" });
        var note = Only();
        var path = Path.Combine(NoteStore.NotesDir, note.Id + ".md");
        var edited = File.ReadAllText(path).Replace("---\noriginal", "tags: [x]\n---\nnew text");
        File.WriteAllText(path, edited);

        Assert.True(NoteStore.Absorb(note, NoteStore.ReadRaw(note)!));

        Assert.Equal("new text", note.Text);
        Assert.Equal(new[] { "tags: [x]" }, note.OtherFrontmatter);
        Assert.Equal(edited, File.ReadAllText(path));
    }

    [Fact]
    public void Our_own_save_is_not_an_outside_edit()
    {
        var note = new Note { Text = "one" };
        NoteStore.Save(note);
        note.Text = "two";
        NoteStore.Save(note);

        Assert.False(NoteStore.Absorb(note, NoteStore.ReadRaw(note)!));
        Assert.Equal("two", Only().Text);
        Assert.False(Directory.Exists(NoteStore.TrashDir));
    }

    // Changes the note's text in its file the way another editor would, behind DeskNotes' back.
    private static void EditOutside(Note note, string from, string to)
    {
        var path = Path.Combine(NoteStore.NotesDir, note.Id + ".md");
        var raw = File.ReadAllText(path);
        Assert.EndsWith(from, raw);
        File.WriteAllText(path, raw[..^from.Length] + to);
    }

    private static Note Only()
    {
        var all = NoteStore.LoadAll();
        return Assert.Single(all);
    }

    private static void Write(string id, string contents)
    {
        Directory.CreateDirectory(NoteStore.NotesDir);
        File.WriteAllText(Path.Combine(NoteStore.NotesDir, id + ".md"), contents);
    }
}
