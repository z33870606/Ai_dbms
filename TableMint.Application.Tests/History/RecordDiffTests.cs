using System.Text.Json;
using TableMint.Application.History;

namespace TableMint.Application.Tests.History;

public sealed class RecordDiffTests
{
    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void Only_changed_fields_are_listed_and_null_equals_missing()
    {
        var changes = RecordDiff.Compute(J("""{"a":1,"b":"x","c":null,"d":[1]}"""), J("""{"a":2,"b":"x","d":[1],"e":"new"}"""));
        Assert.Equal(["a", "e"], changes.Select(c => c.Field));
        Assert.Equal(1, changes[0].Before!.Value.GetInt32());
        Assert.Null(changes[1].Before);
    }

    [Fact]
    public void Creation_lists_every_filled_field_and_clearing_shows_an_empty_after()
    {
        Assert.Equal(["a"], RecordDiff.Compute(null, J("""{"a":1,"b":null}""")).Select(c => c.Field));
        var cleared = Assert.Single(RecordDiff.Compute(J("""{"a":"x"}"""), J("""{"a":null}""")));
        Assert.Null(cleared.After);
    }

    [Fact]
    public async Task Inner_sources_win_and_are_restored_after_leaving_the_scope()
    {
        Assert.Equal(ChangeSources.Manual, ChangeAmbient.Source);
        using (ChangeAmbient.Use(ChangeSources.Import))
        {
            using (ChangeAmbient.UseIfUnset(ChangeSources.Batch)) Assert.Equal(ChangeSources.Import, ChangeAmbient.Source);
            await Task.Run(() =>
            {
                using var inner = ChangeAmbient.Use(ChangeSources.Formula);
                Assert.Equal(ChangeSources.Formula, ChangeAmbient.Source);
            });
            Assert.Equal(ChangeSources.Import, ChangeAmbient.Source);
        }
        Assert.Equal(ChangeSources.Manual, ChangeAmbient.Source);
    }
}
