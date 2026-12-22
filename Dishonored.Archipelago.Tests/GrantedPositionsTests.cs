using Newtonsoft.Json;

namespace Dishonored.Archipelago.Tests;

/// <summary>The item history: which items each marker's saves have, and which items were ever given.</summary>
public sealed class GrantedPositionsTests : IDisposable
{
    private readonly TestFiles _files = new();

    public void Dispose() => _files.Dispose();

    [Fact]
    public void No_marker_is_known_and_has_no_items()
    {
        GrantedPositions history = _files.LoadHistory();

        Assert.True(history.Knows(null));
        Assert.False(history.MarkerContains(null, 1));
    }

    [Fact]
    public void An_unknown_marker_is_not_known_and_cannot_be_asked_about()
    {
        GrantedPositions history = _files.LoadHistory();
        Guid unknown = Guid.NewGuid();

        Assert.False(history.Knows(unknown));
        Assert.Throws<InvalidOperationException>(() => history.MarkerContains(unknown, 1));
    }

    [Fact]
    public void A_branch_has_its_source_items_plus_one_and_is_saved()
    {
        GrantedPositions history = _files.LoadHistory();
        Guid one = history.Branch(null, 1);

        Guid two = history.Branch(one, 2);

        GrantedPositions loaded = _files.LoadHistory();
        Assert.True(loaded.MarkerContains(two, 1));
        Assert.True(loaded.MarkerContains(two, 2));
    }

    // Saves holding the source marker may still exist, so its entry must not change.
    [Fact]
    public void A_branch_leaves_its_source_as_it_was()
    {
        GrantedPositions history = _files.LoadHistory();
        Guid one = history.Branch(null, 1);

        history.Branch(one, 2);

        Assert.False(history.MarkerContains(one, 2));
        Assert.False(_files.LoadHistory().MarkerContains(one, 2));
    }

    [Fact]
    public void Branching_for_an_item_the_save_has_throws()
    {
        GrantedPositions history = _files.LoadHistory();
        Guid one = history.Branch(null, 1);

        Assert.Throws<InvalidOperationException>(() => history.Branch(one, 1));
    }

    [Fact]
    public void Branching_from_an_unknown_marker_throws()
    {
        GrantedPositions history = _files.LoadHistory();

        Assert.Throws<InvalidOperationException>(() => history.Branch(Guid.NewGuid(), 1));
    }

    // The game must never get a marker the file does not have, so a branch that could not be saved is dropped from
    // memory too. Saving again writes out what memory holds.
    [Fact]
    public void A_failed_branch_save_leaves_the_new_marker_out()
    {
        GrantedPositions history = _files.LoadHistory();
        Guid one = history.Branch(null, 1);

        using (TestFiles.HoldOpen(_files.HistoryPath))
        {
            Assert.ThrowsAny<IOException>(() => history.Branch(one, 2));
        }
        history.Save();

        Assert.Equal([one], _files.HistoryMarkersOnDisk());
    }

    [Fact]
    public void A_copy_has_the_same_items_and_is_saved()
    {
        GrantedPositions history = _files.LoadHistory();
        Guid one = history.Branch(null, 1);
        Guid two = history.Branch(one, 2);
        Guid target = Guid.NewGuid();

        Guid copy = history.CopyBranch(two, target);

        GrantedPositions loaded = _files.LoadHistory();
        Assert.Equal(target, copy);
        Assert.True(loaded.Knows(copy));
        Assert.True(loaded.MarkerContains(copy, 1));
        Assert.True(loaded.MarkerContains(copy, 2));
    }

    [Fact]
    public void A_copy_without_a_target_gets_a_new_marker()
    {
        GrantedPositions history = _files.LoadHistory();
        Guid one = history.Branch(null, 1);

        Guid copy = history.CopyBranch(one, null);

        Assert.NotEqual(one, copy);
        Assert.True(history.MarkerContains(copy, 1));
    }

    [Fact]
    public void A_copy_of_no_marker_is_empty()
    {
        GrantedPositions history = _files.LoadHistory();

        Guid copy = history.CopyBranch(null, null);

        Assert.True(history.Knows(copy));
        Assert.False(history.MarkerContains(copy, 1));
    }

    [Fact]
    public void Copying_onto_an_existing_marker_throws()
    {
        GrantedPositions history = _files.LoadHistory();
        Guid one = history.Branch(null, 1);
        Guid copy = history.CopyBranch(one, null);

        Assert.Throws<InvalidOperationException>(() => history.CopyBranch(one, copy));
    }

    [Fact]
    public void Copying_an_unknown_marker_throws()
    {
        GrantedPositions history = _files.LoadHistory();

        Assert.Throws<InvalidOperationException>(() => history.CopyBranch(Guid.NewGuid(), null));
    }

    [Fact]
    public void A_failed_save_leaves_the_copy_out()
    {
        GrantedPositions history = _files.LoadHistory();
        Guid one = history.Branch(null, 1);
        Guid target = Guid.NewGuid();

        using (TestFiles.HoldOpen(_files.HistoryPath))
        {
            Assert.ThrowsAny<IOException>(() => history.CopyBranch(one, target));
        }

        Assert.False(history.Knows(target));
        Assert.False(_files.LoadHistory().Knows(target));
    }

    [Fact]
    public void A_granted_item_is_remembered_across_loads()
    {
        GrantedPositions history = _files.LoadHistory();

        history.RecordGranted(1);

        GrantedPositions loaded = _files.LoadHistory();
        Assert.True(history.WasEverGranted(1));
        Assert.True(loaded.WasEverGranted(1));
        Assert.False(loaded.WasEverGranted(2));
    }

    // The item stays recorded in memory, so this run shows no second popup for it; the file gets it with its next save.
    [Fact]
    public void A_failed_grant_save_keeps_the_item_in_memory()
    {
        GrantedPositions history = _files.LoadHistory();

        using (TestFiles.HoldOpen(_files.HistoryPath))
        {
            Assert.ThrowsAny<IOException>(() => history.RecordGranted(1));
        }

        Assert.True(history.WasEverGranted(1));
        Assert.False(_files.LoadHistory().WasEverGranted(1));
    }

    // A damaged file must throw: starting over with an empty history would give every item again.
    [Fact]
    public void An_empty_file_is_rejected()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_files.HistoryPath)!);
        File.WriteAllText(_files.HistoryPath, "");

        Assert.Throws<InvalidDataException>(() => _files.LoadHistory());
    }

    [Theory]
    [InlineData("markers")]
    [InlineData("granted")]
    public void A_file_missing_a_section_is_rejected(string section)
    {
        _files.LoadHistory().Branch(null, 1);
        string text = File.ReadAllText(_files.HistoryPath);
        File.WriteAllText(_files.HistoryPath, text.Replace($"\"{section}\":", $"\"X{section}\":"));

        Assert.Throws<JsonSerializationException>(() => _files.LoadHistory());
    }
}
