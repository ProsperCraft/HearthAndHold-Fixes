using System.Reflection;
using System.Runtime.Loader;
using HearthAndHold.Core.Dialogue;
using HearthAndHold.Core.Settlements;
using HearthAndHold.Core.Text;
using HearthAndHold.Core.Time;
using ProsperQuestMarkers;
using Vintagestory.API.Util;

AssemblyLoadContext.Default.Resolving += (context, name) => {
    var game = Environment.GetEnvironmentVariable("VINTAGE_STORY")!;
    foreach (var folder in new[] { game, Path.Combine(game, "Lib"), Path.Combine(game, "Mods"),
        Environment.GetEnvironmentVariable("HH_DIR")! }) {
        var file = Path.Combine(folder, name.Name + ".dll");
        if (File.Exists(file)) return context.LoadFromAssemblyPath(file);
    }
    return null;
};
return Run();

static int Run()
{
    int checks = 0;
    void Check(bool condition, string label) { checks++; if (!condition) throw new Exception(label); }
    var mineMethod = typeof(DialogueEngine).GetMethod("Mine", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var letterMethod = typeof(DialogueEngine).GetMethod("LetterFor", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var handIn = typeof(DialogueEngine).GetMethod("HandIn", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var empty = new Dictionary<QuestKind, double>();
    var cultures = new CultureLibrary(); cultures.Add(new CultureDef { Id = "test" });
    var model = new SettlementModel(new SettlementParams(), new SimCalendar(), cultures, 1);
    var town = new Settlement { Id = 1, CultureId = "test" };
    var giver = new Villager { Id = 7, SettlementId = 1, GivenName = "Giver" };
    var receiver = new Villager { Id = 8, SettlementId = 2, GivenName = "Receiver" };
    ((Dictionary<int, Settlement>)model.Settlements)[1] = town;
    ((Dictionary<int, Villager>)model.Villagers)[7] = giver;
    ((Dictionary<int, Villager>)model.Villagers)[8] = receiver;
    var session = new DialogueSession { PlayerUid = "player-A", VillagerId = 7 };
    var localizer = new LangFileLocalizer(new Dictionary<string, string>());
    Quest Make(QuestKind kind = QuestKind.Predators) => new() {
        Id = 1, PlayerUid = "player-A", GiverId = 7, SettlementId = 1, Kind = kind,
        Status = QuestStatus.Active, Needed = 5, TargetSettlementId = 2, ExpiresDay = 100, Radius = 10
    };
    MarkerState Marker(QuestState state, IReadOnlyDictionary<QuestKind, double>? held = null, int id = 7, int sid = 1, string uid = "player-A")
        => MarkerRules.ForVillager(state.Quests, uid, id, sid, held ?? empty);

    // Test against HH's own quest selection, not a parallel reimplementation of Mine.
    foreach (var kind in Enum.GetValues<QuestKind>())
    foreach (var status in Enum.GetValues<QuestStatus>())
    {
        var q = Make(kind); q.Status = status;
        var state = new QuestState { Quests = new() {q} };
        var native = new DialogueEngine(model, localizer, state);
        var selected = (Quest?)mineMethod.Invoke(native, new object[] {session});
        Check((selected != null) == (Marker(state) != MarkerState.None), $"native Mine matches visibility: {kind}/{status}");
        Check(Marker(state, uid: "player-B") == MarkerState.None, $"private to quest owner: {kind}/{status}");
    }
    Check(Marker(new()) == MarkerState.None, "no accepted quest means no marker");
    var pending = Make(); var laterReady = Make(); laterReady.Id = 2; laterReady.Status = QuestStatus.Ready;
    var multi = new QuestState { Quests = new() {pending, laterReady} };
    var multiNative = new DialogueEngine(model, localizer, multi);
    Check(ReferenceEquals(mineMethod.Invoke(multiNative, new object[] {session}), pending), "HH chooses first unfinished giver quest");
    Check(Marker(multi) == MarkerState.Active, "later ready quest does not promise unavailable hand-in");
    pending.Status = QuestStatus.Completed;
    Check(Marker(multi) == MarkerState.Ready, "next ready quest becomes actionable after first completes");

    // Exercise the installed core's real hand-in method for material quests.
    foreach (var kind in new[] {QuestKind.Ore, QuestKind.Food, QuestKind.Timber})
    {
        var q = Make(kind); var state = new QuestState { Quests = new() {q} };
        var engine = new DialogueEngine(model, localizer, state);
        var held = new Dictionary<QuestKind, double> { [kind] = 4.99 };
        Check(Marker(state, held) == MarkerState.Active, $"short materials: {kind}");
        var shortReply = new DialogueReply();
        handIn.Invoke(engine, new object[] {shortReply, giver, town, new DialogueFacts { Day = 10, Held = held }, session});
        Check(shortReply.Completed == null && q.Status == QuestStatus.Active, $"native hand-in refuses short materials: {kind}");
        held[kind] = 5;
        Check(Marker(state, held) == MarkerState.Ready, $"exact material threshold: {kind}");
        var readyReply = new DialogueReply();
        handIn.Invoke(engine, new object[] {readyReply, giver, town, new DialogueFacts { Day = 10, Held = held }, session});
        Check(ReferenceEquals(readyReply.Completed, q) && q.Status == QuestStatus.Completed, $"native hand-in succeeds at threshold: {kind}");
        Check(Marker(state, held) == MarkerState.None, $"marker clears after real completion: {kind}");
        q.Status = QuestStatus.Ready; held[kind] = 0;
        Check(Marker(state, held) == MarkerState.Active, $"dropped materials override stale Ready status: {kind}");
    }

    foreach (var kind in new[] {QuestKind.Escort, QuestKind.Mystery}) {
        var q = Make(kind); q.Status = QuestStatus.Ready;
        var state = new QuestState { Quests = new() {q} };
        var native = new DialogueEngine(model, localizer, state); var reply = new DialogueReply();
        handIn.Invoke(native, new object[] {reply, giver, town, new DialogueFacts(), session});
        Check(reply.Completed == null && Marker(state) == MarkerState.Active, $"special quest has no ordinary gold hand-in: {kind}");
    }
    var letter = Make(QuestKind.Letter); var letters = new QuestState { Quests = new() {letter} };
    var letterNative = new DialogueEngine(model, localizer, letters);
    var destination = new DialogueSession { PlayerUid = "player-A", VillagerId = 8 };
    Check(ReferenceEquals(letterMethod.Invoke(letterNative, new object[] {destination}), letter), "native letter target is any destination resident");
    Check(Marker(letters, id: 8, sid: 2) == MarkerState.Ready, "destination resident gets letter hand-in marker");
    Check(Marker(letters, id: 8, sid: 3) == MarkerState.None, "other town does not get letter marker");
    Check(Marker(letters, id: 8, sid: 2, uid: "player-B") == MarkerState.None, "other player cannot see letter destination");
    QuestBoard.Complete(letter, town, 10);
    Check(Marker(letters, id: 8, sid: 2) == MarkerState.None, "delivered letter marker clears");

    var hunt = Make(); hunt.Needed = 1; var hunts = new QuestState { Quests = new() {hunt} };
    Check(Marker(hunts) == MarkerState.Active, "hunt initially grey");
    QuestBoard.PredatorKilled(hunts, "player-A", 0, 0);
    Check(hunt.Status == QuestStatus.Ready && Marker(hunts) == MarkerState.Ready, "real hunt progress turns marker gold");
    var expiring = Make(); var expires = new QuestState { Quests = new() {expiring} };
    QuestBoard.Expire(expires, 101);
    Check(expiring.Status == QuestStatus.Failed && Marker(expires) == MarkerState.None, "real expiry removes marker");
    Check(MarkerRules.ForVillager(new[] {Make()}, "", 7, 1, empty) == MarkerState.None, "empty player identity rejected");
    Check(MarkerRules.ForVillager(new[] {Make()}, "player-A", -1, 1, empty) == MarkerState.None, "missing villager identity rejected");

    var packet = new MarkerPacket { EntityIds = new long[] {11, 12}, States = new[] {1,2} };
    var roundTrip = SerializerUtil.Deserialize<MarkerPacket>(SerializerUtil.Serialize(packet));
    Check(roundTrip.ValidMarkers()[12] == MarkerState.Ready && roundTrip.ValidMarkers().Count == 2, "native protobuf packet roundtrip");
    Check(new MarkerPacket().ValidMarkers().Count == 0, "empty snapshot clears markers");
    Check(new MarkerPacket {EntityIds = new long[] {1}, States = Array.Empty<int>()}.ValidMarkers().Count == 0, "malformed packet rejected");
    Check(new MarkerPacket {EntityIds = Enumerable.Range(1,65).Select(i=>(long)i).ToArray(), States = Enumerable.Repeat(1,65).ToArray()}.ValidMarkers().Count == 0, "oversize packet rejected");
    Check(new MarkerPacket {EntityIds = new long[] {-1,1,1,2}, States = new[] {2,1,2,9}}.ValidMarkers().Single().Value == MarkerState.Ready, "invalid IDs/states rejected, ready wins duplicate");
    // Map layer (minimap and world map).
    Check(MarkerRules.OnMap(0, 0, 250, 250) && MarkerRules.OnMap(125, 125, 250, 250) && MarkerRules.OnMap(250, 250, 250, 250), "inside the map");
    Check(!MarkerRules.OnMap(-1, 10, 250, 250) && !MarkerRules.OnMap(10, -1, 250, 250) && !MarkerRules.OnMap(251, 10, 250, 250) && !MarkerRules.OnMap(10, 251, 250, 250), "outside the map");
    Check(!MarkerRules.OnMap(double.NaN, 10, 250, 250), "no position");
    Check(QuestMarkersSystem.MapRange == 128 && QuestMarkersSystem.Range == 48, "map range reaches further than overhead range");
    Check(!QuestMarkerRenderer.Color(MarkerState.Ready).SequenceEqual(QuestMarkerRenderer.Color(MarkerState.Active)), "two colours");
    CheckLayer(Check);
    Console.WriteLine($"PASS: {checks} personal-marker, installed-HH dialogue/quest lifecycle, inventory threshold and native packet checks.");
    Console.WriteLine("LIMIT: client GL drawing on screen and on the map, visual placement and a live multiplayer session still need in-game validation after installation.");
    return 0;
}

// Kept apart so the game's libraries are only loaded after the resolver above is in place.
static void CheckLayer(Action<bool, string> check)
{
    // Exactly how WorldMapManager.OnLvlFinalize creates each registered layer.
    var layer = (Vintagestory.GameContent.MapLayer)Activator.CreateInstance(typeof(QuestMarkerMapLayer), new object?[] { null, null })!;
    check(layer.Active && layer.LayerGroupCode == QuestMarkerMapLayer.Code && layer.DataSide == Vintagestory.GameContent.EnumMapAppSide.Client, "map layer is created by the game's own call");
    layer.Render(null!, 0); layer.OnMouseMoveClient(null!, null!, new System.Text.StringBuilder()); layer.Active = false; layer.Render(null!, 0); layer.Dispose(); layer.Dispose();
    check(true, "map layer is safe before the world is ready and after closing");
    var renderer = new QuestMarkerRenderer(null!, new ClientOptions());
    check(renderer.Current.Count == 0, "nothing before the first snapshot");
    renderer.Accept(new MarkerPacket { EntityIds = new long[] {5}, States = new[] {2} });
    check(renderer.Current.Single() is { Key: 5, Value: MarkerState.Ready }, "map and overhead share the snapshot");
    renderer.Clear(); check(renderer.Current.Count == 0, "leaving the world clears the map");
    var off = new QuestMarkerRenderer(null!, new ClientOptions { Enabled = false });
    off.Accept(new MarkerPacket { EntityIds = new long[] {5}, States = new[] {2} });
    check(off.Current.Count == 0, ".hhmarkers off also hides the map markers");
    var manager = typeof(Vintagestory.GameContent.WorldMapManager);
    var map = (Vintagestory.GameContent.WorldMapManager)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(manager);
    map.MapLayerRegistry = new(); map.LayerGroupPositions = new();
    map.RegisterMapLayer<QuestMarkerMapLayer>(QuestMarkerMapLayer.Code, 1.0);
    check(map.MapLayerRegistry[QuestMarkerMapLayer.Code] == typeof(QuestMarkerMapLayer), "registers with the game's map");
}
