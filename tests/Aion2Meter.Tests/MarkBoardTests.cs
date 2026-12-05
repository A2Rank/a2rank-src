using Aion2Meter.Core;
using Aion2Meter.Protocol;

namespace Aion2Meter.Tests;

public class MarkBoardTests
{
    private static MarkMessage Mark(string hex) => Assert.IsType<MarkMessage>(MessageParser.Parse(Convert.FromHexString(hex)));

    [Theory]
    [InlineData("3a9200015e0e000009ec97b0eca780eba781", 1, 3678u, "연지링")]                                   // recording of 2026-12-05 20:29:03
    [InlineData("3a920002ff24000006eab3b5ec8aac", 2, 9471u, "공슬")]
    [InlineData("3a9200039764000010ec84b8eab3b520eca09cec9e91eb8c80", 3, 25751u, "세공 제작대")]                  // an NPC
    [InlineData("3a92000a5e0e000009ec97b0eca780eba781", 10, 3678u, "연지링")]                                  // 10 is the mark shown as 0
    [InlineData("3a9200080000000000", 8, 0u, "")]                                                              // taken off
    public void Reads_a_mark(string hex, int number, uint entity, string name)
    {
        var m = Mark(hex);
        Assert.Equal((number, entity, name), (m.Number, m.Entity, m.Name));
    }

    [Theory]
    [InlineData("3a9200000e5e000009ec97b0eca780eba781")]   // number 0
    [InlineData("3a92000b5e0e000009ec97b0eca780eba781")]   // number 11
    [InlineData("3a9200015e0e00000aec97b0eca780eba781")]   // name length does not fit
    [InlineData("3a920001000000000000")]                   // no entity but a name length
    public void Does_not_read_a_broken_mark(string hex) => Assert.Null(MessageParser.Parse(Convert.FromHexString(hex)));

    [Fact]
    public void Follows_the_marks_of_the_recording()
    {
        var board = new MarkBoard();
        Assert.True(board.Observe(Mark("3a9200015e0e000009ec97b0eca780eba781")));   // 1: 연지링
        Assert.True(board.Observe(Mark("3a920002ff24000006eab3b5ec8aac")));       // 2: 공슬
        Assert.True(board.Observe(Mark("3a92000a5e0e000009ec97b0eca780eba781")));   // 0 on 연지링 (the mark moves: 1 is cleared next)
        Assert.True(board.Observe(Mark("3a9200010000000000")));
        var list = board.Snapshot();
        Assert.Equal(["2", "0"], list.Select(x => x.Label));
        Assert.Equal(["공슬", "연지링"], list.Select(x => x.Name));
    }

    [Fact]
    public void A_mark_put_on_another_target_replaces_the_old_holder()
    {
        var board = new MarkBoard();
        board.Observe(Mark("3a9200039764000010ec84b8eab3b520eca09cec9e91eb8c80"));   // 3 on 세공 제작대
        board.Observe(Mark("3a920003473c000006ed98b8ed9884"));                      // 3 on 호현
        Assert.Equal([("3", "호현", 15431u)], board.Snapshot());
        Assert.False(board.Observe(Mark("3a920003473c000006ed98b8ed9884")));         // the same again: nothing changed
        Assert.False(board.Observe(Mark("3a9200050000000000")));                      // taking off one that is not there
    }
}

public class MarkBoardAlertTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 20, 40, 0, TimeSpan.Zero);

    private static MarkBoard WithMarks()
    {
        var board = new MarkBoard();
        board.Observe(new MarkMessage(1, 15431, "호현"));
        board.Observe(new MarkMessage(4, 35426, "연금 제작 상인"));
        return board;
    }

    [Fact]
    public void Rings_when_a_marked_one_comes_into_view_once_in_30_seconds()
    {
        var board = WithMarks();
        var spawn = new IdentityMessage(15431, "호현", 50, 1, 2009);
        Assert.Equal(("1", "호현"), board.Appeared(spawn, 400, T0));
        Assert.Null(board.Appeared(spawn, 400, T0.AddSeconds(29)));
        Assert.NotNull(board.Appeared(spawn, 400, T0.AddSeconds(30)));
    }

    [Fact]
    public void Does_not_ring_for_an_npc_nor_the_unmarked_nor_me_nor_a_mark_taken_off()
    {
        var board = WithMarks();
        Assert.Null(board.Appeared(new SpawnMessage(35426, ""), 400, T0));                            // an NPC with a mark
        Assert.Null(board.Appeared(new IdentityMessage(777, "남", 50, 1, 2009), 400, T0));
        Assert.Null(board.Appeared(new IdentityMessage(15431, "호현", 50, 1, 2009), 15431, T0));
        board.Observe(new MarkMessage(1, 0, ""));
        Assert.Null(board.Appeared(new IdentityMessage(15431, "호현", 50, 1, 2009), 400, T0));
    }
}

public class MarkBoardPartyTests
{
    [Fact]
    public void Marks_go_when_I_leave_or_join_a_party_and_stay_when_another_member_leaves()
    {
        var board = new MarkBoard();
        Assert.False(board.PartyState(false, 0));
        board.PartyState(true, 0);                                           // joined
        board.Observe(new MarkMessage(1, 15431, "호현"));
        Assert.False(board.PartyState(true, 0));                              // nothing changed: they stay
        Assert.False(board.PartyState(false, 0));                             // the other one left, the party is of one (the tracker sees none): they stay
        Assert.Single(board.Snapshot());
        Assert.False(board.PartyState(true, 0));                              // someone joins my party again: they stay
        Assert.Single(board.Snapshot());
        Assert.True(board.PartyState(false, 1));                              // I left
        Assert.Empty(board.Snapshot());
        board.Observe(new MarkMessage(2, 9471, "공슬"));
        Assert.True(board.PartyState(true, 1));                               // I joined another one: whatever was left is gone
        Assert.Empty(board.Snapshot());
    }
}

public class PartyEndedTests
{
    [Fact]
    public void Disbanding_the_party_takes_the_marks_off()
    {
        var ended = Assert.IsType<PartyEndedMessage>(MessageParser.Parse(Convert.FromHexString("1f9203")));   // 2026-12-05 21:12:06
        Assert.Equal(3, ended.Reason);
        var board = new MarkBoard();
        board.Observe(new MarkMessage(1, 2364, "호현"));
        Assert.True(board.Observe(ended));
        Assert.Empty(board.Snapshot());
    }
}

public class MarkBoardConnectionTests
{
    [Fact]
    public void A_new_connection_starts_the_marks_over_and_the_ones_sent_after_it_come_back()
    {
        var board = new MarkBoard();
        board.Observe(new MarkMessage(1, 8383, "균"));
        board.Observe(new MarkMessage(2, 7129, "승대리"));
        Assert.True(board.Observe(new PartyFormedMessage(1, "호현", "g")));          // 2026-12-05 21:15:25: the party comes first on a new connection
        Assert.Empty(board.Snapshot());
        board.Observe(new MarkMessage(1, 5155, "호현"));                               // and then the marks of those in view
        Assert.Single(board.Snapshot());
    }
}
