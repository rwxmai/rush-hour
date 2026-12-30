using System;
using System.Reflection;
using RealTime.Traffic;
using RealTime.Config;
using UnityEngine;
using F = NetLane.Flags;
using Pos = PathUnit.Position;

namespace RealTime.Config { public partial class RealTimeConfig { public bool AutomaticLanes; } }
namespace UnityEngine { public struct Vector3 { public float x, y, z; } }
namespace SkyTools.Patching {
    public interface IPatch {}
    public abstract class PatchBase : IPatch { protected abstract MethodInfo GetMethod(); }
}
namespace ColossalFramework { public class Singleton<T> where T : new() { public static T instance = new T(); } }
public class RoadBaseAI { public bool m_highwayRules; }
public class CarAI {}
public class PassengerCarAI : CarAI {}
public class CargoTruckAI : CarAI {}
public class VehicleInfo {
    public enum VehicleType { Car = 1 }
    public object m_vehicleAI = new PassengerCarAI();
}
public struct Vehicle {
    public enum Flags { Spawned = 1, WaitingPath = 2, Emergency2 = 4 }
    public Flags m_flags;
    public ushort m_leadingVehicle;
    public uint m_path;
    public byte m_pathPositionIndex;
    public VehicleInfo Info;
}
public class Buffer<T> { public T[] m_buffer = new T[64]; }
public class NetManager {
    public static NetManager instance = new NetManager();
    public Buffer<NetNode> m_nodes = new Buffer<NetNode>();
    public Buffer<NetSegment> m_segments = new Buffer<NetSegment>();
    public Buffer<NetLane> m_lanes = new Buffer<NetLane>();
    public int redraws;
    public void UpdateSegmentRenderer(ushort s, bool b) { redraws++; }
}
public class NetInfo {
    public enum LaneType { Vehicle = 1, TransportVehicle = 2 }
    public enum Direction { Forward = 1, Backward = 2 }
    public class Lane {
        public LaneType m_laneType = LaneType.Vehicle;
        public VehicleInfo.VehicleType m_vehicleType = VehicleInfo.VehicleType.Car;
        public Direction m_finalDirection = Direction.Forward;
        public float m_position;
        public byte m_similarLaneIndex, m_similarLaneCount;
    }
    public Lane[] m_lanes;
    public object m_netAI = new RoadBaseAI();
}
public struct NetSegment {
    public enum Flags { Created = 1, Deleted = 2, Collapsed = 4, Invert = 8 }
    public Flags m_flags;
    public ushort m_startNode, m_endNode;
    public uint m_lanes, m_buildIndex;
    public Vector3 m_startDirection, m_endDirection;
    public NetInfo Info;
}
public struct NetNode {
    public enum Flags { Junction = 1, Deleted = 2, LevelCrossing = 4 }
    public Flags m_flags;
    public ushort[] roads;
    public int CountSegments() => roads.Length;
    public ushort GetSegment(int i) => i < roads.Length ? roads[i] : (ushort)0;
}
public struct NetLane {
    public enum Flags { Forward = 1, Left = 2, Right = 4, LeftForwardRight = 7 }
    public ushort m_flags, m_segment;
    public uint m_nextLane;
    public float m_length, queue;
    public float GetReservedSpace() => queue;
}
public class PathManager {
    public Buffer<PathUnit> m_pathUnits = new Buffer<PathUnit>();
    public static uint GetLaneID(Pos p) => NetManager.instance.m_segments.m_buffer[p.m_segment].m_lanes + p.m_lane;
}
public struct PathUnit {
    public const int FLAG_READY = 1;
    public struct Position { public ushort m_segment; public byte m_lane; }
    public uint m_nextPathUnit;
    public int m_positionCount, m_referenceCount, m_pathFindFlags;
    public Pos[] pos;
    public bool GetPosition(int i, out Pos p) {
        p = default;
        if (i >= m_positionCount) return false;
        p = pos[i];
        return true;
    }
    public static int writes;
    public void SetPosition(int i, Pos p) { writes++; pos[i] = p; }
}

public class City {
    delegate void Visit(ushort id, ref Vehicle car);
    static Visit visit = (Visit)Delegate.CreateDelegate(typeof(Visit),
        typeof(Cars).GetMethod("Prefix", BindingFlags.NonPublic | BindingFlags.Static));
    static NetManager net = NetManager.instance;
    static NetLane[] lane = net.m_lanes.m_buffer;
    static NetSegment[] seg = net.m_segments.m_buffer;
    static PathUnit[] path = ColossalFramework.Singleton<PathManager>.instance.m_pathUnits.m_buffer;
    static RealTimeConfig cfg = new RealTimeConfig { AutomaticLanes = true };
    static int tests;
    static uint frame;

    static void check(bool ok, string s) {
        if (!ok) throw new Exception(s);
        tests++;
    }

    static void road(ushort id, ushort a, ushort b, float x, float z, int first, params F[] arrows) {
        var info = new NetInfo { m_lanes = new NetInfo.Lane[arrows.Length] };
        seg[id] = new NetSegment { m_flags = NetSegment.Flags.Created, m_startNode = a, m_endNode = b,
            m_startDirection = new Vector3 { x=x, z=z }, m_endDirection = new Vector3 { x=-x, z=-z },
            Info = info, m_lanes = (uint)first };
        for (int i = 0; i < arrows.Length; i++) {
            info.m_lanes[i] = new NetInfo.Lane { m_position = i, m_similarLaneIndex = (byte)i,
                m_similarLaneCount = (byte)arrows.Length };
            lane[first+i] = new NetLane { m_segment = id, m_length = 80, m_flags = (ushort)(8 | (int)arrows[i]),
                m_nextLane = (uint)(i+1 == arrows.Length ? 0 : first+i+1) };
        }
    }

    static void window(int left, int right, int straight = 0) {
        for (int i = 0; i < left; i++) Lanes.observe(2, 4);
        for (int i = 0; i < right; i++) Lanes.observe(2, 3);
        for (int i = 0; i < straight; i++) Lanes.observe(2, 5);
        for (int i = 0; i < 2048; i++) Lanes.step(frame++);
    }

    static void drive(ushort id, ushort exit = 3, byte entry = 2, int refs = 1, CarAI ai = null) {
        path[id] = new PathUnit { m_referenceCount = refs, m_pathFindFlags = 1, m_positionCount = 4,
            pos = new [] { new Pos { m_segment = 1 }, new Pos { m_segment = 2, m_lane = entry },
                new Pos { m_segment = exit, m_lane = 1 }, new Pos { m_segment = 6 } } };
        var car = new Vehicle { m_path = id, m_flags = Vehicle.Flags.Spawned,
            Info = new VehicleInfo { m_vehicleAI = ai ?? new PassengerCarAI() } };
        visit(id, ref car);
    }

    public static void run() {
        road(1,1,2,0,1,1,F.Forward,F.Forward,F.Forward);
        road(2,2,3,0,1,4,F.Left,F.Forward,F.Forward | F.Right);
        road(3,3,4,1,0,7,F.Forward,F.Forward);
        road(4,3,5,-1,0,9,F.Forward,F.Forward);
        road(5,3,6,0,1,11,F.Forward,F.Forward);
        road(6,4,7,1,0,13,F.Forward);
        net.m_nodes.m_buffer[2].roads = new ushort[] { 1,2 };
        net.m_nodes.m_buffer[3] = new NetNode { m_flags = NetNode.Flags.Junction, roads = new ushort[] { 2,3,4,5 } };
        Lanes.start(cfg);
        Lanes.step(frame++);
        lane[6].m_flags = 9;
        lane[6].queue = 40;
        drive(10);
        check(path[10].pos[1].m_lane == 1, "balance matching lanes");
        lane[6].m_flags = 13;
        drive(11);
        check(path[11].pos[1].m_lane == 2, "leave unequal arrows alone");
        lane[6].queue = 0;
        window(0,11); window(0,11);
        check(Lanes.find(2,3) == null, "small sample");
        window(0,12,8);
        check(Lanes.find(2,3) == null, "one window");
        window(0,12,8);
        check(lane[6].m_flags == 12 && lane[5].m_flags == 13, "two right turns");
        var plan = Lanes.find(2,3);
        check(plan.outer.matches(2,1) && plan.inner.matches(1,0), "automatic lane connections");
        PathUnit.writes = 0;
        drive(1);
        check(PathUnit.writes == 0, "keep both positions on the outside pair");
        drive(2);
        check(PathUnit.writes == 2, "change both positions on the inside pair");
        check(path[1].pos[1].m_lane == 2 && path[1].pos[2].m_lane == 1, "outside pair");
        check(path[2].pos[1].m_lane == 1 && path[2].pos[2].m_lane == 0, "inside pair");
        drive(3,5);
        check(path[3].pos[1].m_lane == 1, "keep straight traffic out of the turn");
        lane[6].queue = 45;
        drive(4);
        check(path[4].pos[1].m_lane == 1, "shorter queue");
        drive(14,3,2,1,new CargoTruckAI());
        check(path[14].pos[1].m_lane == 1, "freight uses the same connection");
        drive(5,3,2,2);
        check(path[5].pos[1].m_lane == 2, "shared path");
        lane[7].m_flags = 10;
        drive(6);
        check(path[6].pos[1].m_lane == 2, "downstream turn");
        lane[7].m_flags = 9;
        path[12] = new PathUnit { m_referenceCount = 1, m_pathFindFlags = 1, m_positionCount = 2, m_nextPathUnit = 13,
            pos = new [] { new Pos { m_segment = 1 }, new Pos { m_segment = 2, m_lane = 2 } } };
        path[13] = new PathUnit { m_referenceCount = 1, m_pathFindFlags = 1, m_positionCount = 2,
            pos = new [] { new Pos { m_segment = 3, m_lane = 1 }, new Pos { m_segment = 6 } } };
        var car = new Vehicle { m_path = 12, m_flags = Vehicle.Flags.Spawned, Info = new VehicleInfo() };
        visit(12, ref car);
        check(path[12].pos[1].m_lane == 1 && path[13].pos[0].m_lane == 0, "cross path unit boundary");
        lane[6].queue = 0;
        lane[5].queue = 40;
        visit(12, ref car);
        check(path[12].pos[1].m_lane == 1, "same car on same road");
        lane[5].queue = 0;
        window(0,8,12); window(0,8,12);
        check(Lanes.find(2,3) != null, "hold at forty percent");
        window(12,0); window(12,0);
        check(lane[6].m_flags == 13 && lane[5].m_flags == 11, "reverse rush");
        window(0,0); window(0,0);
        check(lane[5].m_flags == 9, "quiet restore");
        road(2,2,3,0,1,4,F.Left,F.Forward,0);
        foreach (ushort id in new ushort[] { 2,3,4,5 })
            ((RoadBaseAI)seg[id].Info.m_netAI).m_highwayRules = true;
        window(0,12); window(0,12);
        check(lane[6].m_flags == 12 && lane[5].m_flags == 13, "highway exit");
        window(0,0); window(0,0);
        check(lane[6].m_flags == 8 && lane[5].m_flags == 9, "restore highway arrows");
        foreach (ushort id in new ushort[] { 2,3,4,5 })
            ((RoadBaseAI)seg[id].Info.m_netAI).m_highwayRules = false;
        road(2,2,3,0,1,4,F.Left,F.Forward,F.Forward | F.Right);
        seg[3].Info.m_lanes[1].m_laneType = NetInfo.LaneType.TransportVehicle;
        window(0,12); window(0,12);
        check(Lanes.find(2,3) == null, "bus lane");
        seg[3].Info.m_lanes[1].m_laneType = NetInfo.LaneType.Vehicle;
        window(0,12); window(0,12);
        seg[3].m_buildIndex++;
        Lanes.step(frame++);
        check(lane[5].m_flags == 9, "road replaced");
        window(0,12); window(0,12);
        cfg.AutomaticLanes = false;
        Lanes.step(frame++);
        check(!Lanes.enabled && lane[6].m_flags == 13 && lane[5].m_flags == 9, "off");
        cfg.AutomaticLanes = true;
        Lanes.step(frame++);
        seg[2].m_flags |= NetSegment.Flags.Invert;
        foreach (var l in seg[2].Info.m_lanes) {
            l.m_finalDirection = NetInfo.Direction.Backward;
            l.m_position *= -1;
        }
        window(0,12); window(0,12);
        check(lane[6].m_flags == 12 && lane[5].m_flags == 13, "inverted road");
        lane[5].m_flags = 10;
        Lanes.step(frame++);
        check(lane[5].m_flags == 10 && lane[6].m_flags == 13, "external edit");
        // remove the first plan, then let the second one expire in its new slot
        road(2,2,3,0,1,4,F.Left,F.Forward,F.Right);
        road(7,8,9,0,1,21,F.Left,F.Forward,F.Right);
        road(8,9,10,1,0,24,F.Forward,F.Forward);
        road(9,9,11,0,1,26,F.Forward);
        net.m_nodes.m_buffer[9] = new NetNode { m_flags = NetNode.Flags.Junction, roads = new ushort[] { 7,8,9 } };
        for (int j = 0; j < 2; j++) {
            for (int i = 0; i < 12; i++) Lanes.observe(7,8);
            window(0,12);
        }
        check(Lanes.find(2,3) != null && Lanes.find(7,8) != null, "two active plans");
        lane[5].m_flags = 10;
        int before = net.redraws;
        Lanes.step(frame++);
        check(net.redraws == before && Lanes.find(2,3) == null, "nothing left to redraw");
        window(0,0); window(0,0);
        check(Lanes.find(7,8) == null && lane[22].m_flags == 9, "restore the moved plan");
        Lanes.stop();
        Console.WriteLine(tests + " checks passed");
    }
}
