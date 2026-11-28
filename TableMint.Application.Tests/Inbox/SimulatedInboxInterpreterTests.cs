using TableMint.Application.Inbox;

namespace TableMint.Application.Tests.Inbox;

/// <summary>模擬 AI 的第一步（只看訊息）：拆句、辨識事件、抽出品項說法與數量，日期換成實際日期。</summary>
public sealed class SimulatedInboxInterpreterTests
{
    private static readonly DateOnly Saturday = new(2026, 11, 28);

    [Fact]
    public void Splits_a_chat_message_into_events_with_terms_quantities_and_dates()
    {
        var understanding = SimulatedInboxInterpreter.Understand(new InboxMessage("LINE 群組：晨光設計工作室",
            "老闆早～\n明天再幫我們送白紙 10 箱、原子筆 2 盒\n上次少送的資料夾 5 個一起補\n還有原子筆改 5 盒，資料夾不變\n謝謝！", Saturday));

        Assert.Equal(["irrelevant", "order", "resupply", "amend", "unchanged", "irrelevant"], understanding.Events.Select(e => e.Type));
        var order = understanding.Events[1];
        Assert.Equal("2026-11-29", order.Date);
        Assert.Equal([("白紙", 10m), ("原子筆", 2m)], order.Items.Select(i => (i.Term, i.Quantity!.Value)));
        Assert.Equal(("資料夾", 5m), (understanding.Events[2].Items[0].Term, understanding.Events[2].Items[0].Quantity!.Value));
        var amend = understanding.Events[3].Items.Single();
        Assert.Equal(("原子筆", 5m, false), (amend.Term, amend.Quantity!.Value, amend.Delta));
        Assert.Equal("資料夾", understanding.Events[4].Items.Single().Term);
        Assert.Equal("LINE 群組：晨光設計工作室", understanding.PartyTerm);
    }

    [Fact]
    public void Recognizes_cancel_delta_and_continuation_after_a_comma()
    {
        var cancel = SimulatedInboxInterpreter.Understand(new InboxMessage("", "那批便利貼先不用了，謝謝", Saturday));
        Assert.Equal(["cancel", "irrelevant"], cancel.Events.Select(e => e.Type));
        Assert.Equal("便利貼", cancel.Events[0].Items.Single().Term);

        var delta = SimulatedInboxInterpreter.Understand(new InboxMessage("", "原子筆多加 2 盒", Saturday)).Events.Single();
        Assert.Equal(("amend", 2m, true), (delta.Type, delta.Items[0].Quantity!.Value, delta.Items[0].Delta));

        // 逗號後只有品項的句子接在前一張新單裡，不另開一張。
        var order = SimulatedInboxInterpreter.Understand(new InboxMessage("", "後天送 A4 影印紙 20 箱，原子筆一盒", Saturday)).Events.Single();
        Assert.Equal([("A4影印紙", 20m), ("原子筆", 1m)], order.Items.Select(i => (i.Term, i.Quantity!.Value)));
        Assert.Equal("2026-11-30", order.Date);

        Assert.Equal("unknown", SimulatedInboxInterpreter.Understand(new InboxMessage("", "下週再說", Saturday)).Events.Single().Type);
    }

    [Theory]
    [InlineData("十二", 12)]
    [InlineData("兩", 2)]
    [InlineData("二十", 20)]
    [InlineData("十", 10)]
    [InlineData("3.5", 3.5)]
    public void Parses_arabic_and_chinese_numbers(string text, decimal expected) =>
        Assert.Equal(expected, SimulatedInboxInterpreter.ParseNumber(text));

    [Theory]
    [InlineData("週五送", "2026-12-04")]
    [InlineData("禮拜六", "2026-11-28")]
    [InlineData("下週一", "2026-11-30")]
    [InlineData("下週日", "2026-12-06")]
    [InlineData("大後天", "2026-12-01")]
    public void Converts_relative_dates_from_today(string text, string expected) =>
        Assert.Equal(expected, SimulatedInboxInterpreter.ParseDate(text, Saturday)!.Value.ToString("yyyy-MM-dd"));

    [Fact]
    public void Decides_conservatively_two_candidates_are_left_for_a_person_and_missing_items_become_questions()
    {
        var a4 = Guid.NewGuid();
        var b4 = Guid.NewGuid();
        var party = Guid.NewGuid();
        var understanding = SimulatedInboxInterpreter.Understand(new InboxMessage("", "明天送白紙 10 箱、膠帶 3 捲", Saturday));
        var candidates = new InboxCandidates(party, [new(party, "晨光", "")], "來源", null, [], [],
            new Dictionary<string, TermCandidates>
            {
                ["白紙"] = new([new(a4, "A4", "別名：白紙"), new(b4, "B4", "別名：白紙")], null, null),
                ["膠帶"] = new([], null, null),
            });

        var decision = SimulatedInboxInterpreter.Decide(understanding, candidates);

        Assert.Equal(party, decision.Party.Chosen);
        var paper = decision.Actions[0];
        Assert.Equal(("add_line", (Guid?)null, 2), (paper.Kind, paper.Item!.Chosen, paper.Item.Options.Count));
        Assert.Equal("2026-11-29", paper.NewOrder!.Date);
        Assert.Equal("clarify", decision.Actions[1].Kind);
        Assert.Contains("膠帶", decision.Actions[1].Question);
    }
}
