namespace Dishonored.Archipelago.Tests;

public sealed class GrantedPositionsTests : IDisposable
{
    private readonly TestFiles _files = new();

    public void Dispose() => _files.Dispose();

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
    public void A_copy_does_not_share_its_set_with_the_original()
    {
        GrantedPositions history = _files.LoadHistory();
        Guid one = history.Branch(null, 1);
        Guid copy = history.CopyBranch(one, null);

        history.Branch(copy, 2);

        Assert.False(history.MarkerContains(one, 2));
        Assert.False(history.MarkerContains(copy, 2));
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

        using (new FileStream(_files.HistoryPath + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => history.CopyBranch(one, target));
        }

        Assert.False(history.Knows(target));
        Assert.False(_files.LoadHistory().Knows(target));
    }
}
