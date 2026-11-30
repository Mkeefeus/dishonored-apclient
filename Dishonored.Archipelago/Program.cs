using System.Threading.Channels;
using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Enums;
using Archipelago.MultiClient.Net.Helpers;
using Archipelago.MultiClient.Net.Models;
using Dishonored.Archipelago;
using Dishonored.Modding;
using Newtonsoft.Json.Linq;

ItemTable itemTable = ItemTable.Load();

Channel<ItemInfo> itemChannel = Channel.CreateUnbounded<ItemInfo>();

await using DishonoredGame game = await DishonoredGame.ConnectAsync();

ItemGranter itemGranter = new(game, itemTable);

async Task ProcessItemsAsync()
{
    await foreach (ItemInfo itemInfo in itemChannel.Reader.ReadAllAsync())
    {
        try
        {
            await itemGranter.GrantAsync(itemInfo);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to process {itemInfo.ItemName} (ID: {itemInfo.ItemId}): {ex}");
        }
    }
}

void OnItemReceived(ReceivedItemsHelper helper)
{
    ItemInfo itemInfo = helper.DequeueItem();
    itemChannel.Writer.TryWrite(itemInfo);
}

Console.WriteLine($"Loaded {itemTable.Items.Count} items");

ArchipelagoSession session = ArchipelagoSessionFactory.CreateSession("localhost", 38281);
session.Items.ItemReceived += OnItemReceived;

LoginResult result = session.TryConnectAndLogin("Dishonored", "Dishonored_Test", ItemsHandlingFlags.AllItems);
if (result is LoginFailure failure)
{
    Console.WriteLine(string.Join(", ", failure.Errors));
    return;
}

LoginSuccessful success = (LoginSuccessful)result;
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

Task itemsProcesser = ProcessItemsAsync();

while (true)
{
    Console.WriteLine("Input a location ID to send (or type 'Exit' to exit)");
    string? input = Console.ReadLine();
    if (input == "Exit" || input is null)
    {
        itemChannel.Writer.Complete();
        await itemsProcesser;
        break;
    }
    if (!long.TryParse(input, out long id))
    {
        Console.WriteLine($"{input} is not a valid ID");
        continue;
    }
    if (!session.Locations.AllLocations.Contains(id))
    {
        Console.WriteLine($"No location with ID {id} found in seed");
        continue;
    }
    if (session.Locations.AllLocationsChecked.Contains(id))
    {
        Console.WriteLine($"Location {id} has already been sent");
        continue;
    }
    await session.Locations.CompleteLocationChecksAsync(id);
    Console.WriteLine($"Sent {session.Locations.GetLocationNameFromId(id)}");
}
