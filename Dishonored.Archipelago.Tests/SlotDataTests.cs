using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Dishonored.Archipelago.Tests;

/// <summary>The slot data model against contract/slot_data.schema.json, which the apworld writes to.</summary>
public sealed class SlotDataTests
{
    // Every option set apart from its neighbours, so a field read into the wrong property shows.
    private const string Example = """
        {
          "format": 1,
          "contract_format": 1,
          "options": {
            "location_groups": ["mission_completion", "runes"],
            "power_unlocks": "items",
            "randomize_blink": true,
            "randomize_heart": false,
            "mission_gating": "replays",
            "goal": "rescue_emily",
            "death_link": true
          }
        }
        """;

    [Fact]
    public void Slot_data_shaped_like_the_schema_is_read()
    {
        SlotData data = JObject.Parse(Example).ToObject<SlotData>()!;

        Assert.Equal(1, data.Format);
        Assert.Equal(1, data.ContractFormat);
        Assert.Equal(["mission_completion", "runes"], data.Options.LocationGroups.Order());
        Assert.Equal("items", data.Options.PowerUnlocks);
        Assert.True(data.Options.RandomizeBlink);
        Assert.False(data.Options.RandomizeHeart);
        Assert.Equal("replays", data.Options.MissionGating);
        Assert.Equal("rescue_emily", data.Options.Goal);
        Assert.True(data.Options.DeathLink);
    }

    // Fails when the schema gains, loses or renames a field, as a reminder to change the model with it.
    [Fact]
    public void The_model_has_the_fields_of_the_schema()
    {
        JObject schema = JObject.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "slot_data.schema.json"))
        );

        Assert.Equal(SchemaFields(schema), ModelFields(typeof(SlotData)));
        Assert.Equal(SchemaFields(schema["properties"]!["options"]!), ModelFields(typeof(SlotOptions)));
    }

    private static List<string> SchemaFields(JToken schema) =>
        [.. ((JObject)schema["properties"]!).Properties().Select(field => field.Name).Order()];

    private static List<string> ModelFields(Type model) =>
        [
            .. model
                .GetProperties()
                .Select(property => property.GetCustomAttribute<JsonPropertyAttribute>()?.PropertyName ?? property.Name)
                .Order(),
        ];
}
