using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Enums;
using Newtonsoft.Json.Linq;

var session = ArchipelagoSessionFactory.CreateSession("localhost", 38281);
var result = session.TryConnectAndLogin("Dishonored", "Dishonored_Test", ItemsHandlingFlags.AllItems);
if (result is LoginFailure failure)
{
    Console.WriteLine(string.Join(", ", failure.Errors));
    return;
}

var success = (LoginSuccessful)result;
Console.WriteLine("Logged in!");
int format = Convert.ToInt32(success.SlotData["format"]);
int contractFormat = Convert.ToInt32(success.SlotData["contract_format"]);

if (format != 1 || contractFormat != 1)
{
    throw new NotSupportedException("Invalid format version");
}

SlotData slotData = JObject.FromObject(success.SlotData).ToObject<SlotData>()
    ?? throw new InvalidOperationException("Slot data was empty");

Console.WriteLine("Options:");
Console.WriteLine($"  - Location groups: {string.Join(", ", slotData.Options.LocationGroups)}");
Console.WriteLine($"  - Power unlocks: {slotData.Options.PowerUnlocks}");
Console.WriteLine($"  - Randomize blink: {slotData.Options.RandomizeBlink}");
Console.WriteLine($"  - Randomize heart: {slotData.Options.RandomizeHeart}");
Console.WriteLine($"  - Mission gating: {slotData.Options.MissionGating}");
Console.WriteLine($"  - Goal: {slotData.Options.Goal}");
Console.WriteLine($"  - DeathLink: {slotData.Options.DeathLink}");
