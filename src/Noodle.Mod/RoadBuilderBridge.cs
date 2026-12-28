using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game.Prefabs;
using Unity.Entities;

namespace Noodle.Mod
{
    // Road Builder is optional. Resolve its public API once, only when
    // its systems are running in this world. Never edit a placed design.
    internal sealed class RoadBuilderBridge
    {
        private const string SystemName = "RoadBuilder.Systems.RoadBuilderSystem";
        private object builder, generation;
        private MethodInfo generate, add, section, lanes;
        private PropertyInfo data;
        internal static bool Loaded => Array.Exists(AppDomain.CurrentDomain.GetAssemblies(),
            a => a.GetName().Name == "RoadBuilder");
        internal bool Available => generate != null && add != null && section != null && lanes != null && data != null;

        internal void Enter(World world)
        {
            if (Available) return;
            try
            {
                foreach (var system in world.Systems)
                {
                    var type = system.GetType();
                    if (type.FullName == "RoadBuilder.Systems.RoadBuilderGenerationDataSystem")
                    {
                        generation = system;
                        data = type.GetProperty("RoadGenerationData");
                    }
                    if (type.FullName != SystemName) continue;
                    builder = system;
                    generate = type.GetMethod("GenerateConfiguration", new[] { typeof(Entity) });
                    add = type.GetMethod("AddPrefab");
                    section = type.Assembly.GetType("RoadBuilder.Utilities.NetworkPrefabGenerationUtil")
                        ?.GetMethod("GetNetSection", BindingFlags.Public | BindingFlags.Static);
                    lanes = type.Assembly.GetType("RoadBuilder.Utilities.NetworkConfigExtensionsUtil")
                        ?.GetMethod("FindLanes")?.MakeGenericMethod(typeof(CarLane));
                }
            }
            catch (Exception e) { Mod.Log.Warn("Road Builder integration unavailable. " + e.Message); }
        }

        internal RoadPrefab Create(Entity edge, int current, int back, int target, bool highway, bool addReturn)
        {
            try
            {
                var context = data.GetValue(generation);
                if (context == null) return null;
                var config = generate.Invoke(builder, new object[] { edge });
                if (config == null) return null;
                bool Driving(object lane)
                {
                    var args = new[] { context, config, lane, null, null };
                    if (!(bool)section.Invoke(null, args) || args[3] == null) return false;
                    var cars = (List<CarLane>)lanes.Invoke(null, new[] { args[3] });
                    return cars.Count == 1 && !cars[0].m_BusLane && !cars[0].m_Twoway;
                }

                var type = config.GetType();
                var layout = (IList)type.GetProperty("Lanes").GetValue(config);
                if (!RoadBuilderLayout.Resize(layout, Driving, current, back, target, addReturn))
                {
                    Mod.Log.Warn($"Road Builder could not identify the {current}+{(addReturn ? 0 : back)} driving lanes on {edge} for {target}+{back}.");
                    return null;
                }
                var counts = back == 0 ? target + " lane one-way" : target + " + " + back;
                type.GetProperty("Name").SetValue(config, "Noodle · " + counts + (highway ? " highway" : " road"));
                var road = add.Invoke(builder, new object[] { config, true }) as RoadPrefab;
                if (road == null) Mod.Log.Warn($"Road Builder did not create {counts} from {edge}.");
                return road;
            }
            catch (Exception e)
            {
                Mod.Log.Warn("Road Builder could not create the lane layout. " + e.GetBaseException().Message);
                return null;
            }
        }
    }
}
