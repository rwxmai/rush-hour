using System;
using System.Reflection;
using SkyTools.Patching;
using UnityEngine;
using F = NetLane.Flags;
using Pos = PathUnit.Position;

namespace RealTime.Traffic {
    sealed class Cars : PatchBase {
        public static readonly IPatch patch = new Cars();
        static long[] seen = new long[65536];
        static PathUnit[] paths => ColossalFramework.Singleton<PathManager>.instance.m_pathUnits.m_buffer;
        static NetSegment[] seg => NetManager.instance.m_segments.m_buffer;

        protected override MethodInfo GetMethod() => typeof(CarAI).GetMethod("SimulationStep",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
            new[] { typeof(ushort), typeof(Vehicle).MakeByRefType(), typeof(Vector3) }, null);

        public static void reset() { Array.Clear(seen, 0, seen.Length); }

        static bool next(ref uint u, ref int i, out Pos p) {
            p = default;
            var units = paths;
            if (++i >= units[u].m_positionCount) {
                u = units[u].m_nextPathUnit;
                i = 0;
            }
            return u != 0 && units[u].GetPosition(i, out p) && p.m_segment != 0;
        }

        // count a car once on entry, even if it sits at the light for a few hundred frames
        static void Prefix(ushort vehicleID, ref Vehicle data) {
            if (!Lanes.enabled || data.m_leadingVehicle != 0) return;
            uint u = data.m_path;
            if (u == 0 || (data.m_flags & (Vehicle.Flags.WaitingPath | Vehicle.Flags.Spawned |
                Vehicle.Flags.Emergency2)) != Vehicle.Flags.Spawned || data.m_pathPositionIndex == 255) {
                seen[vehicleID] = 0;
                return;
            }
            int i = data.m_pathPositionIndex >> 1;
            long id = ((long)u << 8) | (uint)i;
            if (seen[vehicleID] == id || (paths[u].m_pathFindFlags & PathUnit.FLAG_READY) == 0) return;
            if (!paths[u].GetPosition(i, out Pos a)) return;
            seen[vehicleID] = id;
            if (!next(ref u, ref i, out Pos b)) return;
            ushort n = Lanes.observe(a.m_segment, b.m_segment);
            if ((data.m_pathPositionIndex & 1) != 0 || paths[data.m_path].m_referenceCount != 1 ||
                paths[u].m_referenceCount != 1 || !(data.Info.m_vehicleAI is CarAI)) return;

            if (n == 0 || NetManager.instance.m_nodes.m_buffer[n].CountSegments() != 2 ||
                Lanes.direction(a.m_segment, b.m_segment, n) != 0) return;

            uint v = u;
            int j = i;
            if (!next(ref v, ref j, out Pos c) || paths[v].m_referenceCount != 1) return;
            if (!ordinary(a) || !ordinary(b) || !ordinary(c)) return;
            var p = Lanes.find(b.m_segment, c.m_segment);
            if (p == null) {
                balance(u, i, b);
                return;
            }
            if (n == p.node || (b.m_lane != p.outer.from.index && b.m_lane != p.inner.from.index)) return;
            if (c.m_segment != p.to) {
                if (b.m_lane == p.outer.from.index && Lanes.direction(p.from, c.m_segment, p.node) == 0 &&
                    room(p.inner.from, out _)) {
                    b.m_lane = p.inner.from.index;
                    paths[u].SetPosition(i, b);
                }
                return;
            }

            // pick the entry and exit together so the two turning streams don't cross
            uint w = v;
            int k = j;
            if (!next(ref w, ref k, out Pos d)) return;
            ushort end = Lanes.shared(c.m_segment, d.m_segment);
            if (end == 0 || end == p.node) return;
            int turn = Lanes.direction(c.m_segment, d.m_segment, end);
            if (turn == 2) return;
            F need = turn == 0 ? F.Forward : turn < 0 ? F.Left : F.Right;
            float x = cost(p.outer.from, p.outer.to, need), y = cost(p.inner.from, p.inner.to, need);
            if (float.IsInfinity(x) && float.IsInfinity(y)) return;
            bool edge = Math.Abs(x - y) < 6 ? (p.tie = !p.tie) : x < y;
            var connection = edge ? p.outer : p.inner;
            byte entry = connection.from.index;
            byte exit = connection.to.index;
            if (b.m_lane != entry) {
                b.m_lane = entry;
                paths[u].SetPosition(i, b);
            }
            if (c.m_lane != exit) {
                c.m_lane = exit;
                paths[v].SetPosition(j, c);
            }
        }

        static bool ordinary(Pos p) {
            ref var s = ref seg[p.m_segment];
            if ((s.m_flags & (NetSegment.Flags.Created | NetSegment.Flags.Deleted | NetSegment.Flags.Collapsed))
                != NetSegment.Flags.Created) return false;
            var info = s.Info;
            if (!(info?.m_netAI is RoadBaseAI) || p.m_lane >= info.m_lanes.Length) return false;
            var l = info.m_lanes[p.m_lane];
            return l.m_laneType == NetInfo.LaneType.Vehicle && l.m_vehicleType == VehicleInfo.VehicleType.Car;
        }

        static bool room(Lane lane, out float q) {
            ref var data = ref lane.data;
            q = data.GetReservedSpace();
            return q + 8 <= data.m_length;
        }

        static float cost(Lane a, Lane b, F need) {
            F f = b.arrows;
            if (f == 0) f = F.Forward;
            if ((f & need) == 0 || !room(a, out float x) || !room(b, out float y)) return float.PositiveInfinity;
            return x + y;
        }

        // only leave a queue if the adjacent lane still reaches the same turns
        static void balance(uint u, int i, Pos b) {
            ref var s = ref seg[b.m_segment];
            var info = s.Info.m_lanes;
            var cur = info[b.m_lane];
            if (cur.m_similarLaneCount == 1) return;
            var lane = new Lane { id = PathManager.GetLaneID(b) };
            if (lane.id == 0) return;
            float queued = lane.data.GetReservedSpace();
            if (queued < 20) return;
            uint id = s.m_lanes;
            float best = queued - 12;
            byte pick = b.m_lane;
            for (int j = 0; j < info.Length && id != 0; j++) {
                var l = info[j];
                var other = new Lane { id = id };
                id = other.data.m_nextLane;
                if (l.m_laneType != cur.m_laneType || l.m_vehicleType != cur.m_vehicleType ||
                    l.m_finalDirection != cur.m_finalDirection || l.m_similarLaneCount != cur.m_similarLaneCount ||
                    Math.Abs(l.m_similarLaneIndex - cur.m_similarLaneIndex) != 1 ||
                    other.arrows != lane.arrows || !room(other, out float q)) continue;
                if (q >= best) continue;
                best = q;
                pick = (byte)j;
                if (q == 0) break;
            }
            if (pick == b.m_lane) return;
            b.m_lane = pick;
            paths[u].SetPosition(i, b);
        }
    }
}
