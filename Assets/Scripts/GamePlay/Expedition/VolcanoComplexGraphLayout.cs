using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VolcanoNestLayout
{
    private static readonly Vector2Int[] GraphContactSteps =
    {
        Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left,
        new(1, 1), new(1, -1), new(-1, 1), new(-1, -1)
    };

    internal static VolcanoNestLayout GenerateComplexGraph(int width, int height, bool[] allowed, ulong seed,
        Vector2 hubDirection, int spawnCount, int detourCount)
    {
        if (spawnCount is < 2 or > 4 || detourCount is < 1 or > 4)
            throw new ArgumentException("The volcano graph needs two to four spawn anchors and one to four detour anchors.");

        var shape = new ExpeditionRandom(seed ^ 0xa9a071a12c86f95dUL);
        var structure = new ExpeditionRandom(seed);
        bool[] hull = null;
        var maskStorage = new VolcanoNestLayout[25];
        for (int attempt = 0; attempt < 160; attempt++)
        {
            if (attempt % 20 == 0) hull = PlanGraphHull(width, height, allowed, ref shape);
            int approachCount = 5 + structure.NextIndex(2), wardCount = 2 + structure.NextIndex(2);
            int firstSmall = PortalCount + approachCount + 4 + wardCount;
            int roomCount = firstSmall + 5 + structure.NextIndex(2);
            var geometry = new VolcanoNestLayout(width, height, allowed, roomCount, allocateMasks: false);
            var sizes = new VolcanoNestRoomSize[roomCount];
            var tiers = new int[roomCount];
            if (!geometry.PlaceComplexRooms(hull, hubDirection, approachCount, firstSmall, sizes, tiers, ref structure))
                continue;
            int optionalCount = 2 + structure.NextIndex(2);
            var links = geometry.ConnectComplexRooms(hull, firstSmall, optionalCount, tiers, ref structure);
            if (links == null) continue;

            // Only a connected arrangement needs the full tile masks.
            var layout = maskStorage[roomCount];
            if (layout == null) maskStorage[roomCount] = layout = new VolcanoNestLayout(width, height, allowed, roomCount);
            else layout.ClearComplexMasks();
            Array.Copy(geometry.Rooms, layout.Rooms, roomCount);
            if (!layout.CarveRoomGraph(links, true) || layout.Rooms[roomCount - 1].Zone.Depth < 5 ||
                !layout.BuildAntHull(hull, ref structure) ||
                !layout.OpenComplexEntrances(ref structure))
                continue;

            int guard = layout.ChooseCoreApproachGuard(links, sizes);
            if (guard < 0 || !layout.PlaceGraphAnchors(links, sizes, firstSmall, spawnCount, detourCount, ref structure, guard) ||
                !layout.KeepsCombatSpace(sizes)) continue;

            layout.PaintExteriorStain(ref shape, fadeBeforeBoundary: true);
            return layout;
        }
        throw new ArgumentException("No expanded volcano graph fit the room areas and safe layered routes within its saved boundary.");
    }

    private int ChooseCoreApproachGuard(List<Tunnel> links, VolcanoNestRoomSize[] sizes)
    {
        int core = Rooms.Length - 1;
        int approachDepth = Rooms[core].Zone.Depth - 1;
        // A core neighbor at the preceding depth lies on a shortest real entrance-to-core route.
        foreach (var link in links)
            if (link.B == core && sizes[link.A] == VolcanoNestRoomSize.Medium && Rooms[link.A].Zone.Depth == approachDepth)
                return link.A;
        return -1;
    }

    private void ClearComplexMasks()
    {
        Array.Clear(Floor, 0, Floor.Length);
        Array.Clear(Pits, 0, Pits.Length);
        Array.Clear(Open, 0, Open.Length);
        Array.Clear(Entrance, 0, Entrance.Length);
        Array.Clear(Zones, 0, Zones.Length);
    }

    private bool OpenComplexEntrances(ref ExpeditionRandom random)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            if (TryCutPortals(ref random, GraphEntrances, .12f) && FiveFronts() &&
                VerifyGateContacts() && VerifyComplexRoutes()) return true;

            for (int i = 0; i < PortalOwner.Length; i++)
            {
                if (PortalOwner[i] == 0) continue;
                Pits[i] = true;
                Open[i] = false;
                Entrance[i] = false;
                Zones[i] = default;
            }
        }
        return false;
    }

    private bool PlaceComplexRooms(bool[] hull, Vector2 hubDirection, int approachCount, int firstSmall,
        VolcanoNestRoomSize[] sizes, int[] tiers, ref ExpeditionRandom random)
    {
        int core = Rooms.Length - 1;
        Rooms[core] = AntRoom(Vector2.zero, new Vector2(14, 13), ref random);
        sizes[core] = VolcanoNestRoomSize.Core;
        tiers[core] = 4;
        int mediumEntrance = random.NextIndex(PortalCount + 1);
        float rotate = Mathf.Atan2(hubDirection.y, hubDirection.x) * .24f;
        var outerScale = new Vector2(Width * .375f, Height * .369f);
        for (int i = 0; i < PortalCount; i++)
        {
            sizes[i] = i == mediumEntrance ? VolcanoNestRoomSize.Medium : VolcanoNestRoomSize.Large;
            float angle = GraphAngles[i] * Mathf.PI / 180 + rotate;
            if (!PlaceComplexRoom(i, hull, sizes[i], outerScale, angle, .245f, .61f, 1.02f, ref random)) return false;
        }

        int firstMiddle = PortalCount + approachCount, firstWard = firstMiddle + 4;
        if (!PlaceTier(firstWard, firstSmall, 3, new Vector2(Width * .135f, Height * .146f), .8f, 1.17f, ref random) ||
            !PlaceTier(firstMiddle, firstWard, 2, new Vector2(Width * .213f, Height * .222f), .78f, 1.21f, ref random) ||
            !PlaceTier(PortalCount, firstMiddle, 1, new Vector2(Width * .307f, Height * .293f), .70f, 1.31f, ref random))
            return false;

        for (int room = firstSmall; room < core; room++) sizes[room] = VolcanoNestRoomSize.Small;
        return true;

        bool PlaceTier(int first, int end, int tier, Vector2 scale, float min, float max, ref ExpeditionRandom rng)
        {
            float phase = Range(ref rng, 0, 2 * Mathf.PI);
            for (int room = first; room < end; room++)
            {
                sizes[room] = VolcanoNestRoomSize.Medium;
                tiers[room] = tier;
                float angle = phase + (room - first) * (2 * Mathf.PI / (end - first));
                if (!PlaceComplexRoom(room, hull, sizes[room], scale, angle, .6f, min, max, ref rng)) return false;
            }
            return true;
        }
    }

    private bool PlaceComplexRoom(int room, bool[] hull, VolcanoNestRoomSize size, Vector2 scale, float angle,
        float swing, float inner, float outer, ref ExpeditionRandom random)
    {
        Vector2 radius = size switch
        {
            VolcanoNestRoomSize.Large => new Vector2(Range(ref random, 17, 20), Range(ref random, 15.25f, 18)),
            _ => new Vector2(Range(ref random, 12.2f, 14.75f), Range(ref random, 11.7f, 13.25f))
        };
        for (int trial = 0; trial < 120; trial++)
        {
            bool spillAcrossSector = room >= PortalCount && trial >= 40;
            float freedom = spillAcrossSector ? Mathf.PI : swing;
            float direction = angle + Range(ref random, -freedom, freedom);
            float radial = spillAcrossSector ? Range(ref random, inner * .91f, outer * 1.1f) : Range(ref random, inner, outer);
            var center = new Vector2(Mathf.Cos(direction) * radial * scale.x, Mathf.Sin(direction) * radial * scale.y);
            var chamber = AntRoom(center, radius, ref random);
            if (!RoomFits(chamber, room, hull, 2.75f)) continue;
            Rooms[room] = chamber;
            return true;
        }
        return false;
    }

    private List<Tunnel> ConnectComplexRooms(bool[] hull, int firstSmall, int optionalCount, int[] tiers,
        ref ExpeditionRandom random)
    {
        int core = Rooms.Length - 1;
        var links = new List<Tunnel>();
        var choices = new List<(int A, int B, float Weight)>();
        for (int a = 0; a < firstSmall; a++)
        for (int b = a + 1; b <= core; b++)
        {
            if (b >= firstSmall && b != core || Math.Abs(tiers[b] - tiers[a]) > 1) continue;
            if (b < PortalCount && (organicClusters != null || b - a != 1 && b - a != PortalCount - 1)) continue;
            float length = Mathf.Sqrt((Rooms[a].Center - Rooms[b].Center).sqrMagnitude);
            if (length > Width * .40f) continue;
            float preference = b == core ? .61f : tiers[a] != tiers[b] ? .88f : 1;
            if (organicClusters != null && organicAssignments[a] >= 0 && organicAssignments[a] == organicAssignments[b])
                preference *= .78f;
            if (organicClusters != null)
            {
                // Alternate routing priorities repair greedy planar choices without replacing the chambers.
                if (organicRoutingVariant == 1) preference *= 1f / (1 + Math.Max(tiers[a], tiers[b]) * .48f);
                else if (organicRoutingVariant == 2) preference *= 1 + Math.Max(tiers[a], tiers[b]) * .38f;
                else if (organicRoutingVariant == 3) preference *= Range(ref random, .40f, 2.05f);
            }
            choices.Add((a, b, length * preference * Range(ref random, .72f, 1.27f)));
        }
        choices.Sort((a, b) =>
        {
            int compare = a.Weight.CompareTo(b.Weight);
            if (compare == 0) compare = a.A.CompareTo(b.A);
            return compare == 0 ? a.B.CompareTo(b.B) : compare;
        });

        if (organicClusters != null && (organicRoutingVariant == 1 || organicRoutingVariant == 2))
        {
            int start = organicRoutingVariant == 1 ? core : random.NextIndex(PortalCount);
            if (!GrowOrganicTree(start, firstSmall, choices, hull, links, ref random)) return null;
        }
        else
        {
            var component = new int[Rooms.Length];
            for (int i = 0; i < component.Length; i++) component[i] = i;
            foreach (var (a, b, _) in choices)
            {
                if (component[a] == component[b] || !TryGraphTunnel(a, b, hull, links, ref random, out var tunnel, true)) continue;
                links.Add(tunnel);
                int old = component[b], current = component[a];
                for (int i = 0; i < component.Length; i++)
                    if (component[i] == old) component[i] = current;
                if (links.Count == firstSmall) break;
            }
            if (links.Count != firstSmall) return null;
        }

        // Reserve the trunk routes, then fit optional chambers and side connections around them.
        for (int room = firstSmall + optionalCount; room < core; room++)
            if (!PlaceSideChamber(room, firstSmall, false, hull, links, tiers, ref random)) return null;
        for (int room = firstSmall; room < firstSmall + optionalCount; room++)
            if (!PlaceSideChamber(room, firstSmall, true, hull, links, tiers, ref random)) return null;

        int cycleTarget = 4 + random.NextIndex(3);
        for (int minimumRoute = 3; minimumRoute >= 2 && links.Count < core + cycleTarget; minimumRoute--)
        foreach (var (a, b, _) in choices)
        {
            if (links.Count == core + cycleTarget) break;
            if (RouteDistance(a, b, links) < minimumRoute || !TryGraphTunnel(a, b, hull, links, ref random, out var tunnel, true))
                continue;
            links.Add(tunnel);
        }

        int coreLinks = 0;
        foreach (var link in links)
            if (link.B == core) coreLinks++;
        return links.Count >= core + 4 && coreLinks >= 2 ? links : null;
    }

    private bool PlaceSideChamber(int id, int firstSmall, bool leaf, bool[] hull, List<Tunnel> links, int[] tiers,
        ref ExpeditionRandom random)
    {
        if (organicClusters != null)
            return PlaceOrganicSideChamber(id, firstSmall, leaf, hull, links, tiers, ref random);
        var choices = new List<(int Room, float Weight)>();
        for (int trial = 0; trial < 110; trial++)
        {
            float angle = Range(ref random, 0, 2 * Mathf.PI);
            float spread = Range(ref random, .44f, 1.08f);
            Vector2 center = new(Mathf.Cos(angle) * Width * .405f * spread, Mathf.Sin(angle) * Height * .380f * spread);
            var chamber = AntRoom(center, new Vector2(Range(ref random, 9.4f, 11.25f), Range(ref random, 9, 10.65f)), ref random);
            if (!RoomFits(chamber, id, hull, 2.75f) || !FitsAsideFromTunnels(chamber, links)) continue;

            choices.Clear();
            for (int room = 0; room < firstSmall; room++)
            {
                float length = Mathf.Sqrt((Rooms[room].Center - center).sqrMagnitude);
                if (length <= Width * .32f) choices.Add((room, length * Range(ref random, .78f, 1.15f)));
            }
            choices.Sort((a, b) => a.Weight != b.Weight ? a.Weight.CompareTo(b.Weight) : a.Room.CompareTo(b.Room));
            Rooms[id] = chamber;
            foreach (var (room, _) in choices)
            {
                if (!TryGraphTunnel(room, id, hull, links, ref random, out var first, true)) continue;
                links.Add(first);
                if (leaf) return true;

                foreach (var (other, _) in choices)
                {
                    if (room == other || Math.Abs(tiers[room] - tiers[other]) > 1 ||
                        !TryGraphTunnel(other, id, hull, links, ref random, out var second, true)) continue;
                    links.Add(second);
                    return true;
                }
                links.RemoveAt(links.Count - 1);
            }
            Rooms[id] = null;
        }
        return false;
    }

    private static bool FitsAsideFromTunnels(Room room, List<Tunnel> links)
    {
        foreach (var link in links)
        {
            if (room.OrganicShape != null)
            {
                for (int i = 1; i < link.Path.Length; i++)
                    if (!OrganicTunnelClearsRoom(room, link.Path[i - 1], link.Path[i], link.Radius + 2.8f)) return false;
                continue;
            }
            Vector2 extent = room.Radius * 1.14f + Vector2.one * (link.Radius + 2.8f);
            Vector2 Scale(Vector2 p) => new((p.x - room.Center.x) / extent.x, (p.y - room.Center.y) / extent.y);
            for (int i = 1; i < link.Path.Length; i++)
                if (SegmentDistance(Vector2.zero, Scale(link.Path[i - 1]), Scale(link.Path[i])) < 1) return false;
        }
        return true;
    }

    private bool KeepsCombatSpace(VolcanoNestRoomSize[] sizes)
    {
        var floor = new int[sizes.Length];
        var combat = new int[sizes.Length];
        var evade = new int[sizes.Length];
        for (int i = 0; i < Open.Length; i++)
        {
            if (!Open[i]) continue;
            int room = Zones[i].RoomId;
            if (room < 0 || room >= sizes.Length) continue;
            floor[room]++;
            var cell = Cell(i);
            bool fits = true;
            for (int y = -1; fits && y <= 1; y++)
            for (int x = -1; fits && x <= 1; x++)
            {
                int n = Index(cell + new Vector2Int(x, y));
                fits = n >= 0 && Open[n] && Zones[n].RoomId == room;
            }
            if (!fits) continue;
            combat[room]++;
            if ((Center(cell) - Meteors[room].Position).sqrMagnitude > 1.85f * 1.85f) evade[room]++;
        }

        for (int i = 0; i < sizes.Length; i++)
        {
            var minimum = sizes[i] switch
            {
                VolcanoNestRoomSize.Core => (Floor: 530, Combat: 426, Evasion: 417),
                VolcanoNestRoomSize.Large => (Floor: 779, Combat: 649, Evasion: 640),
                VolcanoNestRoomSize.Medium => (Floor: 442, Combat: 350, Evasion: 341),
                _ => (Floor: 262, Combat: 190, Evasion: 181)
            };
            if (floor[i] < minimum.Floor || combat[i] < minimum.Combat || evade[i] < minimum.Evasion) return false;
        }
        return true;
    }

    private bool VerifyGateContacts()
    {
        for (int i = 0; i < Open.Length; i++)
        {
            if (!Open[i]) continue;
            var cell = Cell(i);
            byte gate = PortalOwner[i];
            foreach (var step in GraphContactSteps)
            {
                int n = Index(cell + step);
                if (n < 0 || !Allowed[n]) continue;
                if (gate == 0 && !Open[n] && !Pits[n]) return false;
                if (gate == 0 || !Open[n] || PortalOwner[n] == gate) continue;
                // A cut gate may touch only its chamber, including corner contact with another route.
                if (PortalOwner[n] != 0 || Zones[n].RoomId != GraphEntrances[Zones[i].RoomId - 100]) return false;
            }
        }
        return true;
    }

    private bool VerifyComplexRoutes()
    {
        const byte standable = 1;
        const byte reached = 2;
        var state = new byte[Open.Length];
        int outside = -1;
        for (int i = 0; i < Open.Length; i++)
        {
            if (Pits[i] || !Allowed[i] || !ClearPortalIndex(i)) continue;
            state[i] = standable;
            if (outside < 0 && !Open[i]) outside = i;
        }

        int core = Index(Vector2Int.zero);
        if (outside < 0 || state[core] != standable) return false;
        var pending = new List<int>();
        int connectedGates = 0;
        Flood(core, true);
        if (connectedGates != (1 << PortalCount) - 1) return false;
        foreach (var gate in AntEntrances)
            if (state[Index(Vector2Int.FloorToInt(gate.Position))] != reached) return false;
        foreach (var room in Rooms)
            if (state[Index(Vector2Int.FloorToInt(room.Center))] != reached) return false;

        Flood(outside, false);
        // All exterior standing positions share the apron after every gate is closed.
        for (int i = 0; i < state.Length; i++)
            if (!Open[i] && state[i] == standable) return false;
        return true;

        void Flood(int start, bool inside)
        {
            pending.Clear();
            pending.Add(start);
            state[start] = reached;
            for (int j = 0; j < pending.Count; j++)
            {
                int current = pending[j];
                var cell = Cell(current);
                foreach (var step in Steps)
                {
                    int n = Index(cell + step);
                    if (n < 0 || state[n] != standable) continue;
                    if (Open[n] != inside)
                    {
                        if (inside) connectedGates |= PortalOwner[current];
                        continue;
                    }
                    state[n] = reached;
                    pending.Add(n);
                }
            }
        }
    }
}
