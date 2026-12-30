using System;
using System.Collections.Generic;
using RealTime.Config;
using UnityEngine;
using F = NetLane.Flags;

namespace RealTime.Traffic {
    struct Demand {
        int left, right, total, last, streak;

        public void add(int d) {
            if (d == -1) left++;
            if (d == 1) right++;
            total++;
        }

        // wait for the same answer twice so a single green light can't flip the lanes
        public int finish(int old) {
            if (total == 0 && old == 0 && streak == 0) return 0;
            int d = 0;
            if (total >= 12) {
                if (5 * left >= 3 * total) d = -1;
                else if (5 * right >= 3 * total) d = 1;
                else if (old != 0 && 5 * (old < 0 ? left : right) >= 2 * total) d = old;
            }
            left = right = total = 0;
            streak = d == old ? 0 : d == last ? streak + 1 : 1;
            last = d;
            if (streak < 2) return old;
            streak = 0;
            return d;
        }
    }

    struct Lane {
        public uint id;
        public byte index;
        public float pos;

        public ref NetLane data => ref NetManager.instance.m_lanes.m_buffer[id];
        public F arrows => (F)data.m_flags & F.LeftForwardRight;

        public void set(F f) {
            data.m_flags = (ushort)(((F)data.m_flags & ~F.LeftForwardRight) | f);
        }
    }

    struct Connection {
        public Lane from, to;

        public bool matches(byte entry, byte exit) => from.index == entry && to.index == exit;
    }

    class Plan {
        public ushort from, to, node;
        public uint a, b;
        public int dir, slot;
        public Connection outer, inner;
        public F original, innerOriginal, turn;
        public bool tie;
    }

    static class Lanes {
        const int window = 2048;
        static RealTimeConfig config;
        static Demand[] count;
        static Plan[] plans;
        static List<int> active = new List<int>();
        static NetSegment[] seg => NetManager.instance.m_segments.m_buffer;
        static NetNode[] nodes => NetManager.instance.m_nodes.m_buffer;
        public static bool enabled => plans != null;

        public static void start(RealTimeConfig cfg) { config = cfg; }

        public static void stop() {
            clear();
            config = null;
        }

        static void clear() {
            foreach (int k in active) restore(plans[k]);
            active.Clear();
            count = null;
            plans = null;
            Cars.reset();
        }

        public static void step(uint frame) {
            if (config == null || !config.AutomaticLanes) {
                if (enabled) clear();
                return;
            }
            if (!enabled) {
                count = new Demand[2 * seg.Length];
                plans = new Plan[count.Length];
                Cars.reset();
            }
            if (active.Count != 0) {
                int i = (int)(frame % (uint)active.Count);
                int k = active[i];
                if (!valid(plans[k])) {
                    restore(plans[k]);
                    plans[k] = null;
                    count[k] = default;
                    remove(i);
                }
            }

            // spread the work over a whole window instead of scanning every road at once
            for (int k = (int)(frame % window); k < count.Length; k += window) {
                var p = plans[k];
                int old = p == null ? 0 : p.dir, d = count[k].finish(old);
                if (old == d) continue;
                if (p != null) {
                    restore(p);
                    plans[k] = null;
                    remove(p.slot);
                }
                if (d != 0 && (plans[k] = build(k, d)) != null) active.Add(k);
            }
        }

        static void remove(int i) {
            int last = active.Count - 1;
            if (i != last) {
                active[i] = active[last];
                plans[active[i]].slot = i;
            }
            active.RemoveAt(last);
        }

        static bool road(ushort s) =>
            (seg[s].m_flags & (NetSegment.Flags.Created | NetSegment.Flags.Deleted | NetSegment.Flags.Collapsed))
                == NetSegment.Flags.Created && seg[s].Info?.m_netAI is RoadBaseAI;

        static bool highway(ushort s) => (seg[s].Info?.m_netAI as RoadBaseAI)?.m_highwayRules == true;

        static F arrows(Lane lane) => lane.arrows == 0 ? F.Forward : lane.arrows;

        public static ushort shared(ushort a, ushort b) {
            if (a == 0 || b == 0 || a == b) return 0;
            var roads = seg;
            ushort x = roads[a].m_startNode, y = roads[a].m_endNode;
            ushort s = roads[b].m_startNode, t = roads[b].m_endNode;
            bool u = x == s || x == t;
            bool v = y == s || y == t;
            return u == v ? (ushort)0 : u ? x : y;
        }

        static int key(ushort s, ushort n) => 2 * s + (seg[s].m_startNode == n ? 0 : 1);

        static Vector3 vector(ushort s, ushort n) =>
            seg[s].m_startNode == n ? seg[s].m_startDirection : seg[s].m_endDirection;

        public static int direction(ushort a, ushort b, ushort n) {
            var x = vector(a, n);
            var y = vector(b, n);
            float c = x.z * y.x - x.x * y.z;
            if (Math.Abs(c) >= .5f) return c > 0 ? -1 : 1;
            return x.x * y.x + x.z * y.z < 0 ? 0 : 2;
        }

        public static ushort observe(ushort a, ushort b) {
            ushort n = shared(a, b);
            if (n == 0 || (nodes[n].m_flags & NetNode.Flags.Junction) == 0) return n;
            int d = direction(a, b, n);
            if (d != 2) count[key(a, n)].add(d);
            return n;
        }

        public static Plan find(ushort a, ushort b) {
            if (active.Count == 0) return null;
            ushort n = shared(a, b);
            if (n == 0) return null;
            var p = plans[key(a, n)];
            return p != null && p.node == n && valid(p) ? p : null;
        }

        // sort in the driver's direction, even for roads drawn backwards
        static bool pair(ushort s, ushort n, bool enter, int d, out Lane edge, out Lane inner) {
            edge = inner = default;
            bool fwd = (seg[s].m_endNode == n) == enter;
            if ((seg[s].m_flags & NetSegment.Flags.Invert) != 0) fwd = !fwd;
            var dir = fwd ? NetInfo.Direction.Forward : NetInfo.Direction.Backward;
            var info = seg[s].Info.m_lanes;
            uint id = seg[s].m_lanes;
            // keep the best 2 so every lane pushed out of the pair only needs one arrow check
            F turn = d < 0 ? F.Left : F.Right;
            for (int i = 0; i < info.Length; i++) {
                if (id == 0) return false;
                var l = info[i];
                var lane = new Lane { id = id, index = (byte)i, pos = l.m_position * (fwd ? d : -d) };
                id = lane.data.m_nextLane;
                if ((l.m_finalDirection & dir) == 0 || (l.m_vehicleType & VehicleInfo.VehicleType.Car) == 0) continue;
                if (l.m_laneType != NetInfo.LaneType.Vehicle || l.m_vehicleType != VehicleInfo.VehicleType.Car ||
                    l.m_finalDirection != dir || lane.data.m_segment != s) return false;
                if (edge.id == 0 || lane.pos > edge.pos) {
                    var old = edge;
                    edge = lane;
                    lane = old;
                }
                if (lane.id == 0) continue;
                if (inner.id == 0 || lane.pos > inner.pos) {
                    var old = inner;
                    inner = lane;
                    lane = old;
                }
                if (enter && lane.id != 0 && (lane.arrows & turn) != 0) return false;
            }
            return inner.id != 0 && edge.pos > inner.pos;
        }

        static Plan build(int k, int d) {
            ushort s = (ushort)(k / 2), n = k % 2 == 0 ? seg[s].m_startNode : seg[s].m_endNode;
            if (n == 0 || !road(s)) return null;
            ref var node = ref nodes[n];
            if ((node.m_flags & (NetNode.Flags.Junction | NetNode.Flags.Deleted | NetNode.Flags.LevelCrossing))
                != NetNode.Flags.Junction) return null;
            int degree = node.CountSegments();
            if (degree < 3 || degree > 4) return null;
            ushort t = 0;
            for (int i = 0; i < 8; i++) {
                ushort v = node.GetSegment(i);
                if (v == 0 || v == s) continue;
                if (!road(v)) return null;
                if (direction(s, v, n) != d) continue;
                if (t != 0) return null;
                t = v;
            }
            if (t == 0) return null;
            if (!pair(t, n, false, d, out var outside, out var inside) ||
                !pair(s, n, true, d, out var edge, out var inner)) return null;
            F original = edge.arrows, innerOriginal = inner.arrows, turn = d < 0 ? F.Left : F.Right;
            F entry = arrows(edge);
            if (entry != turn && entry != (turn | F.Forward) && (!highway(s) || entry != F.Forward)) return null;
            if (arrows(inner) != F.Forward) return null;
            var p = new Plan { slot = active.Count, from = s, to = t, node = n, dir = d, turn = turn,
                original = original, innerOriginal = innerOriginal,
                outer = new Connection { from = edge, to = outside },
                inner = new Connection { from = inner, to = inside },
                a = seg[s].m_buildIndex, b = seg[t].m_buildIndex };
            p.outer.from.set(p.turn);
            p.inner.from.set(p.turn | F.Forward);
            NetManager.instance.UpdateSegmentRenderer(s, true);
            return p;
        }

        static bool valid(Plan p) =>
            seg[p.from].m_buildIndex == p.a && seg[p.to].m_buildIndex == p.b &&
            road(p.from) && road(p.to) &&
            shared(p.from, p.to) == p.node && p.outer.from.data.m_segment == p.from &&
            p.inner.from.data.m_segment == p.from && p.outer.to.data.m_segment == p.to &&
            p.inner.to.data.m_segment == p.to && p.outer.from.arrows == p.turn &&
            p.inner.from.arrows == (p.turn | F.Forward);

        static void restore(Plan p) {
            if (seg[p.from].m_buildIndex != p.a || !road(p.from)) return;
            bool edge = p.original != p.turn && p.outer.from.data.m_segment == p.from && p.outer.from.arrows == p.turn;
            bool inner = p.innerOriginal != (p.turn | F.Forward) && p.inner.from.data.m_segment == p.from &&
                p.inner.from.arrows == (p.turn | F.Forward);
            if (!edge && !inner) return;
            if (edge) p.outer.from.set(p.original);
            if (inner) p.inner.from.set(p.innerOriginal);
            NetManager.instance.UpdateSegmentRenderer(p.from, true);
        }
    }
}
