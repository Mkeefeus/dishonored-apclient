using System.Threading.Channels;
using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Enums;
using Archipelago.MultiClient.Net.Helpers;
using Archipelago.MultiClient.Net.Models;
using Dishonored.Archipelago;
using Dishonored.Modding;
using Newtonsoft.Json.Linq;

ItemTable itemTable = ItemTable.Load();

Channel<ReceivedItem> itemChannel = Channel.CreateUnbounded<ReceivedItem>();

await using DishonoredGame game = await DishonoredGame.ConnectAsync();

ItemGame itemGame = new(game, game.SaveMarkers.Get("SF_Archipelago"));
ItemGranter itemGranter = new(itemGame, itemTable);

// Cancelled when the user types Exit, so a wait for the game can be stopped.
using CancellationTokenSource shutdown = new();

void OnItemReceived(ReceivedItemsHelper helper)
{
    ItemInfo itemInfo = helper.DequeueItem();
    ReceivedItem receivedItem = new(helper.Index, itemInfo.ItemId, itemInfo.ItemName);
    itemChannel.Writer.TryWrite(receivedItem);
}

Log.Info($"Loaded {itemTable.Items.Count} items from items.json");

ArchipelagoSession session = ArchipelagoSessionFactory.CreateSession("localhost", 38281);
session.Items.ItemReceived += OnItemReceived;

LoginResult result = session.TryConnectAndLogin("Dishonored", "Dishonored_Test", ItemsHandlingFlags.AllItems);
if (result is LoginFailure failure)
{
    Log.Error($"Login failed: {string.Join(", ", failure.Errors)}");
    return;
}

LoginSuccessful success = (LoginSuccessful)result;
Log.Info($"Logged in as slot {success.Slot}");
GrantedPositions grantedPositions = GrantedPositions.Load(session.RoomState.Seed, success.Slot);
int format = Convert.ToInt32(success.SlotData["format"]);
int contractFormat = Convert.ToInt32(success.SlotData["contract_format"]);

if (format != 1 || contractFormat != 1)
{
    throw new NotSupportedException("Invalid format version");
}

SlotData slotData = JObject.FromObject(success.SlotData).ToObject<SlotData>()
    ?? throw new InvalidOperationException("Slot data was empty");

Log.Info("Options:");
Log.Info($"  - Location groups: {string.Join(", ", slotData.Options.LocationGroups)}");
Log.Info($"  - Power unlocks: {slotData.Options.PowerUnlocks}");
Log.Info($"  - Randomize blink: {slotData.Options.RandomizeBlink}");
Log.Info($"  - Randomize heart: {slotData.Options.RandomizeHeart}");
Log.Info($"  - Mission gating: {slotData.Options.MissionGating}");
Log.Info($"  - Goal: {slotData.Options.Goal}");
Log.Info($"  - DeathLink: {slotData.Options.DeathLink}");

ItemWorker itemWorker = new(
    itemGame,
    itemGranter,
    itemTable,
    grantedPositions,
    itemChannel.Reader,
    TimeProvider.System
);
Task itemsProcesser = itemWorker.RunAsync(shutdown.Token);

while (true)
{
    Console.WriteLine("Input a location ID to send (or type 'Exit' to exit)");
    string? input = Console.ReadLine();
    if (input == "Exit" || input is null)
    {
        // Stops a wait for the game, then ends the worker's loop.
        shutdown.Cancel();
        itemChannel.Writer.Complete();
        await itemsProcesser; // never throws: ItemWorker.RunAsync handles every ending
        break;
    }
    if (!long.TryParse(input, out long id))
    {
        Log.Warning($"{input} is not a valid location ID");
        continue;
    }
    if (!session.Locations.AllLocations.Contains(id))
    {
        Log.Warning($"No location with ID {id} in this seed");
        continue;
    }
    if (session.Locations.AllLocationsChecked.Contains(id))
    {
        Log.Info($"Location {id} was already sent");
        continue;
    }
    await session.Locations.CompleteLocationChecksAsync(id);
    Log.Info($"Sent location {id}: {session.Locations.GetLocationNameFromId(id)}");
}
