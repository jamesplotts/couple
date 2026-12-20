using System;
using System.Collections.Generic;
using System.Linq;
using Game.Messages;
using HarmonyLib;
using Model;
using Model.AI;
using Model.AI.Waypoints;
using RollingStock;
using Track;
using Track.Search;
using UI.ContextMenu;
using UI.EngineControls;

namespace Couple
{
    // Adds "Couple" to a car's right-click menu. The game builds that menu in
    // CarPickable.HandleShowContextMenu and shows it at the end, so the car is noted on the way in
    // and the button goes in just before the menu is shown.
    [HarmonyPatch(typeof(CarPickable), "HandleShowContextMenu")]
    internal static class CarMenuPatch
    {
        [ThreadStatic] internal static Car Building;

        private static void Prefix(Car car) => Building = car;

        private static Exception Finalizer(Exception __exception)
        {
            Building = null;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(ContextMenu), nameof(ContextMenu.Show))]
    internal static class MenuShowPatch
    {
        private static void Prefix(ContextMenu __instance)
        {
            Car car = CarMenuPatch.Building;
            if (car == null)
                return;
            try
            {
                BaseLocomotive loco = TrainController.Shared?.SelectedLocomotive;
                if (loco == null || loco.IsInBardo || car.IsInBardo || loco.EnumerateCoupled().Contains(car))
                    return;
                __instance.AddButton(ContextMenuQuadrant.General, "Couple", () => Coupler.Go(loco, car));
            }
            catch (Exception e)
            {
                ModEntry.Log?.Warning("Couple: couldn't add the menu item: " + e.Message);
            }
        }
    }

    internal static class Coupler
    {
        private const int DefaultMph = 15;

        private const float Adjacent = 4f;      // a train end this close to the car needs room first
        private const float PullAway = 6f;
        private const float MinPreferredDetour = 500f;
        private const float MaxPreferredDetour = 1000f;

        // Orders the engine's Auto Engineer to the nearer free end of the car (by route) to couple.
        // Right up against the car, it first pulls a few metres away, then comes back to couple.
        internal static void Go(BaseLocomotive loco, Car car, bool roomMade = false, int? restoreMph = null)
        {
            try
            {
                if (!roomMade && TryPullAway(loco, car))
                    return;
                IGraphView graph = Graph.Shared.Current;
                List<Car> train = loco.EnumerateCoupled().ToList();
                float trainLen = AutoEngineerPlanner.CalculateTotalLength(train);
                float maxDetour = UnityEngine.Mathf.Clamp(trainLen * 2.5f, MinPreferredDetour, MaxPreferredDetour);

                PlacementPlan? bestAny = null;
                PlacementPlan? bestPreferred = null;
                var reasons = new List<string>();
                // The train end the engine block (loco + tender / MU power) is on: couple the car to
                // the consist's far end when it has non-power cars and doesn't require a huge detour.
                WaypointEnd? engineEnd = EngineEnd(train);
                WaypointEnd[] arriving = engineEnd.HasValue ? new[] { WaypointEnd.A, WaypointEnd.B } : new[] { WaypointEnd.Nearest };
                foreach (Car.End end in new[] { Car.End.F, Car.End.R })
                {
                    if (car[car.EndToLogical(end)].IsCoupled)
                        continue;
                    Location mark = PosedWaypoint.CouplerMark(graph, car, end);
                    BodyToward toward = WaypointPose.ToBodyToward(PosedWaypoint.CouplerBodySide(mark));
                    foreach (WaypointEnd arrive in arriving)
                    {
                        PlacementPlan plan = PosedWaypoint.Plan(loco, graph, mark, car.id, arrive, toward, null, end);
                        if (!plan.IsPlanned || !plan.Waypoint.HasValue)
                        {
                            if (!string.IsNullOrEmpty(plan.Message))
                                reasons.Add(plan.Message);
                            continue;
                        }
                        if (bestAny == null || plan.RouteDistance < bestAny.Value.RouteDistance)
                            bestAny = plan;
                        if (engineEnd.HasValue && arrive != engineEnd.Value
                            && (bestPreferred == null || plan.RouteDistance < bestPreferred.Value.RouteDistance))
                            bestPreferred = plan;
                    }
                }
                PlacementPlan? best = bestPreferred.HasValue && bestAny.HasValue
                    && bestPreferred.Value.RouteDistance <= bestAny.Value.RouteDistance + maxDetour
                    ? bestPreferred
                    : bestAny;
                var orders = new AutoEngineerOrdersHelper(loco, new AutoEngineerPersistence(loco.KeyValueObject));
                if (best == null)
                {
                    if (restoreMph.HasValue && orders.Mode == AutoEngineerMode.Waypoint)
                        orders.SetOrdersValue(null, null, restoreMph.Value, null, null);
                    string why = reasons.Count > 0 ? reasons[0] : "both ends of it are already coupled";
                    Say($"Couple: {loco.DisplayName} can't get to {car.DisplayName}: {why}");
                    return;
                }
                int mph = restoreMph ?? (orders.Mode != AutoEngineerMode.Off && orders.Orders.MaxSpeedMph > 0 ? orders.Orders.MaxSpeedMph : DefaultMph);
                orders.SetWaypointOrder(best.Value.Waypoint.Value, mph);
                Say($"Couple: {loco.DisplayName} heading for {car.DisplayName} ({best.Value.RouteDistance:0} m) to couple.");
            }
            catch (Exception e)
            {
                ModEntry.Log?.Error("Couple: " + e);
                Say("Couple: couldn't send the engine: " + e.Message);
            }
        }

        // Which end of the consist the locomotive/tender power block sits at when pulling non-power
        // cars, or null when running light (loco + tender / MU power only) or with power in the
        // middle / at both ends.
        private static WaypointEnd? EngineEnd(List<Car> train)
        {
            if (train == null || train.Count < 2)
                return null;
            bool IsPower(Car c) => c.CarType.IsLocomotive || c.CarType.IsTender;
            bool endAPower = IsPower(train[0]);
            bool endBPower = IsPower(train[train.Count - 1]);
            if (endAPower == endBPower)
                return null;
            return endAPower ? WaypointEnd.A : WaypointEnd.B;
        }

        // When an end of the train is right at a free end of the car: a waypoint a few metres past
        // the train's other end, away from the car, and a watch to come back once it's there.
        private static bool TryPullAway(BaseLocomotive loco, Car car)
        {
            Graph graph = Graph.Shared;
            List<Car> train = loco.EnumerateCoupled().ToList();
            Location endA = train[0].LocationFor(Car.LogicalEnd.A);
            Location endB = train[train.Count - 1].LocationFor(Car.LogicalEnd.B);
            UnityEngine.Vector3 pa = graph.GetPosition(endA), pb = graph.GetPosition(endB);
            float nearest = float.MaxValue;
            UnityEngine.Vector3 carEnd = UnityEngine.Vector3.zero;
            bool aNear = true;
            foreach (Car.LogicalEnd le in new[] { Car.LogicalEnd.A, Car.LogicalEnd.B })
            {
                if (car[le].IsCoupled)
                    continue;
                UnityEngine.Vector3 c = graph.GetPosition(car.LocationFor(le));
                float da = UnityEngine.Vector3.Distance(c, pa), db = UnityEngine.Vector3.Distance(c, pb);
                if (UnityEngine.Mathf.Min(da, db) < nearest)
                {
                    nearest = UnityEngine.Mathf.Min(da, db);
                    aNear = da <= db;
                    carEnd = c;
                }
            }
            if (nearest > Adjacent)
                return false;
            Location far = aNear ? endB : endA;
            Location one = graph.LocationByMoving(far, PullAway, false, true);
            Location two = graph.LocationByMoving(far, -PullAway, false, true);
            Location away = UnityEngine.Vector3.Distance(graph.GetPosition(one), carEnd) > UnityEngine.Vector3.Distance(graph.GetPosition(two), carEnd) ? one : two;
            if (UnityEngine.Vector3.Distance(graph.GetPosition(away), graph.GetPosition(far)) < PullAway * 0.5f)
                return false;   // no room behind it: try straight in
            var orders = new AutoEngineerOrdersHelper(loco, new AutoEngineerPersistence(loco.KeyValueObject));
            int restoreMph = orders.Mode != AutoEngineerMode.Off && orders.Orders.MaxSpeedMph > 0 ? orders.Orders.MaxSpeedMph : DefaultMph;
            orders.SetWaypointOrder(new OrderWaypoint(Graph.LocationToString(away), null), 5);
            Watcher.Wait(loco, car, restoreMph);
            Say($"Couple: {loco.DisplayName} is right up against {car.DisplayName}; pulling away {PullAway:0} m first.");
            return true;
        }

        private static void Say(string text)
        {
            ModEntry.Log?.Info(text);
            global::Console.Log(text);
        }
    }
}

namespace Couple
{
    // Brings an engine back to couple once it has pulled away from the car.
    internal sealed class Watcher : UnityEngine.MonoBehaviour
    {
        private static Watcher _shared;
        private readonly System.Collections.Generic.Dictionary<string, (Model.Car car, float since, int restoreMph)> _waiting =
            new System.Collections.Generic.Dictionary<string, (Model.Car, float, int)>();
        private float _next;

        internal static void Wait(Model.BaseLocomotive loco, Model.Car car, int restoreMph)
        {
            if (_shared == null)
            {
                var go = new UnityEngine.GameObject("Couple Watcher");
                UnityEngine.Object.DontDestroyOnLoad(go);
                _shared = go.AddComponent<Watcher>();
            }
            _shared._waiting[loco.id] = (car, UnityEngine.Time.realtimeSinceStartup, restoreMph);
        }

        internal static void Stop()
        {
            if (_shared != null)
                UnityEngine.Object.Destroy(_shared.gameObject);
            _shared = null;
        }

        private void Update()
        {
            if (UnityEngine.Time.realtimeSinceStartup < _next || _waiting.Count == 0)
                return;
            _next = UnityEngine.Time.realtimeSinceStartup + 0.5f;
            foreach (string id in new System.Collections.Generic.List<string>(_waiting.Keys))
            {
                var (car, since, restoreMph) = _waiting[id];
                if (!TrainController.Shared.TryGetCarForId(id, out Model.Car found) || !(found is Model.BaseLocomotive loco) || car == null
                    || UnityEngine.Time.realtimeSinceStartup - since > 180f)
                {
                    _waiting.Remove(id);
                    continue;
                }
                var orders = new UI.EngineControls.AutoEngineerOrdersHelper(loco, new Model.AI.AutoEngineerPersistence(loco.KeyValueObject));
                if (orders.Mode != Game.Messages.AutoEngineerMode.Waypoint)
                {
                    _waiting.Remove(id);   // taken off waypoints: called off
                    continue;
                }
                if (orders.Orders.Waypoint.HasValue || UnityEngine.Mathf.Abs(loco.velocity) > 0.05f)
                    continue;
                _waiting.Remove(id);
                Coupler.Go(loco, car, roomMade: true, restoreMph: restoreMph);
            }
        }
    }
}
