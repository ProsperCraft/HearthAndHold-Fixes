using System.Reflection.Emit;
using HarmonyLib;
using HearthAndHold.Core.Settlements;
using HearthAndHold.Villages;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace ProsperCraft.HHEconomy;

public sealed class Balance
{
    public int Reserve = 12;
    public double MaxQuestShare = .20;
    public int MaxQuestGears = 12;
    public double DailyIncomePerResident = .06;
    public double DailyIncomePerWorker = .10;
    public double MaxSavingsPerResident = 10;
    public double EmergencyFoodPerResident = .65;
    public double DeliveryMultiplier = 4;
    public double CaravanChancePerGrade = .12;
    public double CaravanRevenueMultiplier = 1.75;
    public double ProsperityBonus = .15;
    public double GrainPerHarvest = 1;
    public bool MaintainFarms = true;
    public bool RepairFences = true;
    public bool RaiseExposedFences = true;
    public bool ProtectCrops = true;
    public int CloseGateAfterSeconds = 15;
    public int FertilityFloor = 50;
    public double FarmScale = 2.5;
    public int FarmPathWidth = 2;
    public bool FarmerRounds = true;
    public bool SpreadVillagers = true;
    public bool GardenWater = true;

    public void Validate()
    {
        static void Range(double x, double max, double min = 0)
        {
            if (!double.IsFinite(x) || x < min || x > max)
                throw new ArgumentException($"Expected {min} to {max}, got {x}");
        }
        Range(Reserve, 10000); Range(MaxQuestShare, 1); Range(MaxQuestGears, 10000);
        Range(DailyIncomePerResident, 10); Range(DailyIncomePerWorker, 10);
        Range(MaxSavingsPerResident, 1000); Range(EmergencyFoodPerResident, 1);
        Range(DeliveryMultiplier, 20, 1); Range(CaravanChancePerGrade, 1d/3);
        Range(CaravanRevenueMultiplier, 10, 1); Range(ProsperityBonus, 1);
        Range(GrainPerHarvest, 10); Range(CloseGateAfterSeconds, 3600); Range(FertilityFloor, 100); Range(FarmScale, 3, 1); Range(FarmPathWidth, 4);
    }
}

public sealed class Economy : ModSystem
{
    internal static Balance Rules = new();
    Harmony? harmony;
    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

    public override void StartServerSide(ICoreServerAPI api)
    {
        if (api.ModLoader.GetMod("hearthandhold")?.Info.Version is not ("0.11.2" or "0.11.3"))
        {
            api.Logger.Warning("[HHEconomy] Requires Hearth & Hold 0.11.2 or 0.11.3. Disabled.");
            return;
        }
        const string file = "HHEconomy.json";
        try
        {
            var config = api.LoadModConfig<Balance>(file);
            if (config == null) api.StoreModConfig(config = new Balance(), file);
            harmony = new Harmony("prospercraft.hheconomy");
            Install(harmony, config);
            Rounds.Start(api);
            Crowds.Start(api);
            api.Logger.Notification("[HHEconomy] Treasury, trade and settlement production enabled. Farm maintenance {0}", config.MaintainFarms);
        }
        catch (Exception ex)
        {
            Dispose();
            api.Logger.Error("[HHEconomy] Disabled after startup error {0}", ex);
        }
    }

    public static void Install(Harmony h, Balance config)
    {
        config.Validate();
        Rules = config;
        HarmonyMethod Hook(string name) => new(typeof(Economy), name);
        h.Patch(AccessTools.Method(typeof(QuestBoard), "Offer"), postfix: Hook(nameof(Quote)));
        h.Patch(AccessTools.Method(typeof(QuestBoard), "Complete"), prefix: Hook(nameof(Limit)), postfix: Hook(nameof(Deliver)));
        h.Patch(AccessTools.Method(typeof(SettlementModel), "Eat"), prefix: Hook(nameof(Produce)));
        h.Patch(AccessTools.Method(typeof(CaravanNet), "Daily"), transpiler: Hook(nameof(Dispatch)));
        h.Patch(AccessTools.Method(typeof(CaravanNet), "Arrive"), prefix: Hook(nameof(BeforeSale)), postfix: Hook(nameof(AfterSale)));
        if (config.MaintainFarms) Farms.Install(h);
        if (config.SpreadVillagers) Crowds.Install(h);
    }

    public override void Dispose()
    {
        harmony?.UnpatchAll(harmony.Id);
        Farms.Clear();
        Crowds.Clear();
    }

    static int Budget(Settlement town, int reward)
    {
        int cash = TradeEconomy.Purse(town, town.Residents.Count);
        int limit = Math.Min(cash - Rules.Reserve, (int)Math.Floor(cash * Rules.MaxQuestShare));
        return Math.Max(0, Math.Min(Math.Min(reward, Rules.MaxQuestGears), limit));
    }

    static void Quote(Settlement s, SettlementModel? model, ref QuestOffer? __result)
    {
        if (__result is not { } o || o.RewardGears <= 0) return;
        var payer = o.Kind == QuestKind.Letter ? model?.GetSettlement(o.TargetSettlementId) ?? s : s;
        int pay = Budget(payer, o.RewardGears);
        // Keep narrative chains available for standing. Avoid asking for unpaid supplies.
        if (o.Kind is QuestKind.Food or QuestKind.Timber or QuestKind.Ore)
        {
            if (pay == 0) { __result = null; return; }
            int count = Math.Max(1, (int)Math.Ceiling(o.Needed * (double)pay / o.RewardGears));
            if (o.Kind == QuestKind.Food) count = Math.Min(count, pay * 4);
            o = o with { Needed = count };
        }
        __result = o with { RewardGears = pay };
    }

    static bool Limit(Quest q, Settlement s, Settlement? payer, ref int __result)
    {
        if (q.Status == QuestStatus.Completed) { __result = 0; return false; }
        q.RewardGears = Budget(payer ?? s, q.RewardGears);
        return true;
    }

    static void Deliver(Quest q, Settlement s, bool __runOriginal, int __result)
    {
        if (!__runOriginal || q.Status != QuestStatus.Completed) return;
        q.RewardGears = __result;
        double extra = q.Needed * (Rules.DeliveryMultiplier - 1);
        if (q.Kind == QuestKind.Food) s.Grain += extra / 20;
        if (q.Kind == QuestKind.Timber) s.AddGood("timber", extra / 2);
        if (q.Kind == QuestKind.Ore) s.AddGood("ore", extra * .08);
    }

    // Called once per simulated day, after production and before consumption.
    static void Produce(SettlementModel __instance, Settlement s)
    {
        int workers = __instance.ResidentsOf(s).Count(v => v.Alive && v.Job is
            Job.Farmer or Job.Hunter or Job.Herder or Job.Smith or Job.Innkeeper or Job.Builder);
        Daily(s, workers);
    }

    public static void Daily(Settlement s, int workers)
    {
        int n = s.Residents.Count;
        if (n == 0 || s.IsDead) return;
        int cash = TradeEconomy.Purse(s, n);
        double cap = Rules.Reserve + Rules.MaxSavingsPerResident * n;
        bool thriving = s.Rationing == 0 && s.Hunger < .05 && cash >= Rules.Reserve + 4 * n;
        double production = Math.Clamp(s.Fields / Math.Max(1, s.LandCapacityFields), 0, 1);
        double income = n * Rules.DailyIncomePerResident + workers * Rules.DailyIncomePerWorker * (1 + production);
        s.AddGood("gears", Math.Clamp(cap - s.Good("gears"), 0, income));
        if (s.Rationing == 2 || s.Hunger >= .2)
            s.Grain += Math.Clamp(n * 75d - s.FoodStores, 0, n * Rules.EmergencyFoodPerResident);
        if (!thriving) return;
        s.Fields += Math.Clamp(s.LandCapacityFields - s.Fields, 0, workers * Rules.ProsperityBonus / 100);
        if (s.Good("timber") < 40) s.AddGood("timber", workers * Rules.ProsperityBonus / 4);
    }

    // Preserve the native random stream, cargo, journey, crew, risk and route checks.
    static IEnumerable<CodeInstruction> Dispatch(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var rate = code.Single(i => i.opcode == OpCodes.Ldc_R8 && Equals(i.operand, .06d));
        rate.operand = Rules.CaravanChancePerGrade;
        return code;
    }

    static void BeforeSale(Settlement from, out double __state)
    {
        TradeEconomy.Purse(from, from.Residents.Count);
        __state = from.Good("gears");
    }

    static void AfterSale(Settlement from, double __state)
    {
        double earned = Math.Max(0, from.Good("gears") - __state);
        from.AddGood("gears", Math.Round(earned * (Rules.CaravanRevenueMultiplier - 1)));
    }
}
