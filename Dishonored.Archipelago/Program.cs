using System.Threading.Channels;

using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Enums;
using Archipelago.MultiClient.Net.Helpers;
using Archipelago.MultiClient.Net.Models;

using Dishonored.Archipelago;
using Dishonored.Modding;
using Dishonored.Modding.Bridge;

using Newtonsoft.Json.Linq;

ItemTable itemTable = ItemTable.Load();

Channel<ReceivedItem> itemChannel = Channel.CreateUnbounded<ReceivedItem>();

await using DishonoredGame game = await DishonoredGame.ConnectAsync();

ItemGranter itemGranter = new(game, itemTable);

// Cancelled when the user types Exit, so a wait for the game can be stopped.
using CancellationTokenSource shutdown = new();

// Waits until the game is drawing frames and the marker can be read, then returns the marker. There is no time limit:
// the player may sit in the main menu for as long as they like. Throws OperationCanceledException when cancelled.
async Task<Guid?> GetSaveMarkerGuidAsync(SaveMarker marker, CancellationToken cancellation)
{
    bool reportedWaiting = false;
    while (true)
    {
        try
        {
            if (await game.IsDrawingFramesAsync(cancellation))
            {
                Guid? guid = await marker.ReadAsync();
                if (reportedWaiting)
                {
                    Log.Info("The game is ready");
                }
                return guid;
            }
        }
        catch (BridgeException)
        {
            // Not ready yet: no player (main menu) or a load in progress.
        }
        if (!reportedWaiting)
        {
            Log.Info("Waiting for the game (main menu, loading or \"Press any key\")");
            reportedWaiting = true;
        }
        await Task.Delay(250, cancellation);
    }
}

async Task ProcessItemsAsync(GrantedPositions grantedPositions, CancellationToken cancellation)
{
    SaveMarker saveMarker = game.SaveMarkers.Get("SF_Archipelago");
    Guid? lastSeenMarkerGuid = await GetSaveMarkerGuidAsync(saveMarker, cancellation);
    Log.Info($"Starting with marker {Log.Short(lastSeenMarkerGuid)}");
    Dictionary<long, ReceivedItem> receivedItems = [];
    HashSet<long> notGrantable = []; // items the client cannot give yet (not implemented, not in items.json)
    Guid? reportedUnknownMarker = null;
    bool reportedUnreadableMarker = false;
    bool reportedWeaponHold = false; // said once per strip, not on every check
    while (true)
    {
        // Check every 500ms for items
        using CancellationTokenSource timeout = new(TimeSpan.FromMilliseconds(500));
        bool isChannelOpen = true;
        try
        {
            isChannelOpen = await itemChannel.Reader.WaitToReadAsync(timeout.Token);
        }
        catch (OperationCanceledException) { }
        if (!isChannelOpen)
        {
            break;
        }
        // if there are items in the channel, add them to the receivedItems dict
        while (itemChannel.Reader.TryRead(out ReceivedItem? receivedItem))
        {
            receivedItems.TryAdd(receivedItem.Index, receivedItem);
        }
        Guid? gameCurrentMarkerGuid;
        // Check if game is ready to recieve items
        try
        {
            gameCurrentMarkerGuid = await saveMarker.ReadAsync();
            reportedUnreadableMarker = false;
        }
        catch (BridgeException)
        {
            if (!reportedUnreadableMarker)
            {
                Log.Warning($"Failed to check marker GUID. Is game paused or loading?");
                reportedUnreadableMarker = true;
            }
            continue;
        }
        if (gameCurrentMarkerGuid != lastSeenMarkerGuid)
        {
            Log.Info(
                $"Marker changed from {Log.Short(lastSeenMarkerGuid)} to {Log.Short(gameCurrentMarkerGuid)}: a save was loaded"
            );
            // Grant nothing until the loaded game is running ("Press any key" blocks every game command). The marker is
            // read again once it is, in case another save was loaded in the meantime.
            lastSeenMarkerGuid = await GetSaveMarkerGuidAsync(saveMarker, cancellation);
        }
        if (!grantedPositions.Knows(lastSeenMarkerGuid))
        {
            // Said once per marker, not on every check.
            if (reportedUnknownMarker != lastSeenMarkerGuid)
            {
                Log.Warning(
                    $"Marker {Log.Short(lastSeenMarkerGuid)} is not in the item history (a save from another seed, or the history file was replaced?). Nothing is given to this save."
                );
                reportedUnknownMarker = lastSeenMarkerGuid;
            }
            continue;
        }
        reportedUnknownMarker = null;
        // Null until the first weapon of this check asks the game; the other weapons reuse the answer.
        bool? weaponHoldRequired = null;
        foreach (ReceivedItem receivedItem in receivedItems.Values)
        {
            long index = receivedItem.Index;
            ItemInfo itemInfo = receivedItem.ItemInfo;
            string itemName = $"#{index} {itemInfo.ItemName}";
            if (notGrantable.Contains(index) || grantedPositions.MarkerContains(lastSeenMarkerGuid, index))
            {
                continue;
            }

            // check if item must be delayed due to inventory stripping (Flooded, Outsider Dream)
            if (
                itemTable.ItemsById.TryGetValue(itemInfo.ItemId, out ContractItem? contractItem)
                && contractItem.Group == "weapons"
            )
            {
                try
                {
                    // if weaponHoldRequried is null, set it to retval of HasBackupSync()
                    weaponHoldRequired ??= await game.Inventory.HasBackupAsync();
                }
                catch (BridgeException)
                {
                    // The game cannot answer (loading?). Hold the weapon and ask again on the next check.
                    continue;
                }
                if (weaponHoldRequired == true)
                {
                    if (!reportedWeaponHold)
                    {
                        Log.Info($"Holding {itemName} and any other weapons until the stripped inventory is restored");
                        reportedWeaponHold = true;
                    }
                    continue;
                }
                if (reportedWeaponHold)
                {
                    Log.Info("Inventory restored: giving the held weapons");
                    reportedWeaponHold = false;
                }
            }

            // Only an item the player has never received gets a popup. A top-up after a load is given silently.
            bool grantedBefore = grantedPositions.WasEverGranted(index);

            // Create a new marker guid for current item set. The history knows it before the game does.
            Guid nextMarkerGuid;
            try
            {
                nextMarkerGuid = grantedPositions.Branch(lastSeenMarkerGuid, index);
            }
            catch (IOException ex)
            {
                Log.Error($"Could not write the item history, so {itemName} was not given: {ex.Message}");
                break;
            }

            GrantResult granted;
            try
            {
                granted = await itemGranter.GrantAsync(itemInfo, saveMarker.Change(lastSeenMarkerGuid, nextMarkerGuid));
            }
            catch (SaveMarkerChangedException ex)
            {
                // Nothing was given. The next check sees the new marker and starts again.
                Log.Info($"A save was loaded before {itemName} could be given (marker is now {Log.Short(ex.Actual)})");
                break;
            }
            catch (BridgeException ex)
            {
                // The grant may or may not have run. The marker says which.
                Guid? markerNow;
                try
                {
                    markerNow = await saveMarker.ReadAsync();
                }
                catch (BridgeException)
                {
                    Log.Warning(
                        $"Giving {itemName} failed ({ex.Message}) and the marker cannot be read; trying again later"
                    );
                    break;
                }
                if (markerNow == nextMarkerGuid)
                {
                    Log.Warning(
                        $"Giving {itemName} reported an error ({ex.Message}), but the marker shows it was given"
                    );
                    granted = GrantResult.Granted;
                }
                else if (markerNow == lastSeenMarkerGuid)
                {
                    Log.Warning($"Giving {itemName} failed: {ex.Message}; trying again later");
                    break;
                }
                else
                {
                    Log.Info(
                        $"A save was loaded while {itemName} was being given (marker is now {Log.Short(markerNow)})"
                    );
                    break;
                }
            }
            catch (Exception ex)
            {
                Log.Error($"Unexpected error giving {itemName}: {ex}");
                continue;
            }

            if (granted is GrantResult.AlreadyHad or GrantResult.ClientOnly)
            {
                // Nothing was given, so the game did not change the marker. Count the item as received anyway.
                try
                {
                    await saveMarker.ChangeAsync(lastSeenMarkerGuid, nextMarkerGuid);
                }
                catch (SaveMarkerChangedException ex)
                {
                    Log.Info(
                        $"A save was loaded before {itemName} could be recorded (marker is now {Log.Short(ex.Actual)})"
                    );
                    break;
                }
                catch (BridgeException ex)
                {
                    Log.Warning($"Could not record {itemName} in the save: {ex.Message}; trying again later");
                    break;
                }
            }
            else if (granted is not (GrantResult.Granted or GrantResult.ClientOnly))
            {
                // It cannot succeed until the client changes, so it is not tried again this run.
                notGrantable.Add(index);
                Log.Info($"{itemName} skipped until the client restarts ({granted})");
                continue;
            }

            Log.Info($"{itemName}: {granted}, marker {Log.Short(lastSeenMarkerGuid)} -> {Log.Short(nextMarkerGuid)}");
            lastSeenMarkerGuid = nextMarkerGuid;

            try
            {
                grantedPositions.RecordGranted(index);
            }
            catch (IOException ex)
            {
                // The marker step is already saved; only the popup record is missing, so at worst a popup repeats.
                Log.Warning($"Could not record {itemName} as given: {ex.Message}");
            }

            if (granted is (GrantResult.Granted or GrantResult.ClientOnly) && !grantedBefore)
            {
                try
                {
                    await itemGranter.NotifyAsync(itemInfo);
                }
                catch (Exception ex)
                {
                    Log.Warning($"Could not show the popup for {itemName}: {ex.Message}");
                }
            }
        }
    }
}

// Runs the item worker and reports how it ended. Without this, an exception would end the worker silently: nothing
// awaits it until Exit, so items would just stop arriving.
async Task RunItemWorkerAsync(GrantedPositions grantedPositions, CancellationToken cancellation)
{
    try
    {
        await ProcessItemsAsync(grantedPositions, cancellation);
    }
    catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
    {
        // Exit was typed while the worker was waiting for the game.
    }
    catch (Exception ex)
    {
        Log.Error(
            $"The item worker has stopped unexpectedly. No more items will be given until the client restarts: {ex}"
        );
    }
}

void OnItemReceived(ReceivedItemsHelper helper)
{
    ItemInfo itemInfo = helper.DequeueItem();
    ReceivedItem receivedItem = new(helper.Index, itemInfo);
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

Task itemsProcesser = RunItemWorkerAsync(grantedPositions, shutdown.Token);

while (true)
{
    Console.WriteLine("Input a location ID to send (or type 'Exit' to exit)");
    string? input = Console.ReadLine();
    if (input == "Exit" || input is null)
    {
        // Stops a wait for the game, then ends the worker's loop.
        shutdown.Cancel();
        itemChannel.Writer.Complete();
        await itemsProcesser; // never throws: RunItemWorkerAsync handles every ending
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
