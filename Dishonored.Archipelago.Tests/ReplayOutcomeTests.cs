using Dishonored.Modding;
using static Dishonored.Archipelago.Tests.TestData;

namespace Dishonored.Archipelago.Tests;

/// <summary>What the player keeps: the end state, plus a 0 for each hub item the mission used up.</summary>
public sealed class ReplayOutcomeTests
{
    [Fact]
    public void An_item_used_up_in_the_mission_gets_a_zero()
    {
        PlayerSnapshot outcome = ReplayOutcome.From(Snapshot(("Rewire", 2)), Snapshot(("Rewire", 2)), Snapshot());

        Assert.Equal("Rewire×0", Items(outcome));
    }

    [Fact]
    public void An_item_the_mission_start_took_is_kept()
    {
        PlayerSnapshot outcome = ReplayOutcome.From(Snapshot(("Note", 1)), Snapshot(), Snapshot());

        Assert.Equal("", Items(outcome));
    }

    [Fact]
    public void Gained_items_stay()
    {
        PlayerSnapshot outcome = ReplayOutcome.From(
            Snapshot(("Rune", 3)),
            Snapshot(("Rune", 3)),
            Snapshot(("Rune", 5), ("Key", 1))
        );

        Assert.Equal("Rune×5, Key×1", Items(outcome));
    }

    [Fact]
    public void Without_a_start_snapshot_the_end_is_used_as_is()
    {
        PlayerSnapshot outcome = ReplayOutcome.From(Snapshot(("Rewire", 2)), null, Snapshot(("Rune", 5)));

        Assert.Equal("Rune×5", Items(outcome));
    }

    [Fact]
    public void An_item_already_at_zero_at_the_start_is_kept()
    {
        PlayerSnapshot outcome = ReplayOutcome.From(Snapshot(("Rewire", 2)), Snapshot(("Rewire", 0)), Snapshot());

        Assert.Equal("", Items(outcome));
    }
}
