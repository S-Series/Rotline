using UnityEngine;

public sealed class EnemySteering
{
    private const int MaximumNeighbours = 24;
    // How far ahead of the body walls are tested each physics step.
    private const float WallProbe = 0.25f;
    // The body may overlap a wall cell this much before it counts as blocked.
    private const float BodySkin = 0.05f;
    // A wall this close on the straight line makes an approaching enemy follow the route instead.
    private const float RouteLookahead = 3f;
    private const float SightSampleSpacing = 0.5f;
    private const float SightCheckInterval = 0.25f;
    private readonly Transform self;
    private readonly Collider2D selfCollider;
    private readonly NavigationService navigation;
    private readonly Transform target;
    private readonly Collider2D[] neighbours = new Collider2D[MaximumNeighbours];
    private readonly ContactFilter2D enemyFilter;
    private readonly float separationRadius;
    private readonly float separationWeight;
    private float bodyRadius;
    private float nextSightCheck;
    private bool routing;

    public EnemySteering(Transform self, Collider2D selfCollider, NavigationService navigation,
        float separationRadius, float separationWeight, Transform target = null)
    {
        this.self = self;
        this.selfCollider = selfCollider;
        this.navigation = navigation;
        this.target = target;
        if (selfCollider != null) bodyRadius = selfCollider.bounds.extents.x;
        // Spread the line checks of enemies that spawned together.
        nextSightCheck = Time.time + Random.value * SightCheckInterval;
        this.separationRadius = Mathf.Max(0f, separationRadius);
        this.separationWeight = Mathf.Clamp01(separationWeight);
        enemyFilter = new ContactFilter2D { useTriggers = false };
        enemyFilter.SetLayerMask(1 << LayerMask.NameToLayer("Enemy"));
    }

    public Vector2 Direction(Vector2 position, Vector2 approach, bool towardTarget)
    {
        Vector2 separation = Separation(position);
        if (towardTarget && navigation != null && target != null) approach = Route(position, approach);
        Vector2 desired = approach + separation * separationWeight;
        if (desired.sqrMagnitude <= 0.0001f) return Vector2.zero;

        // Separation alone should make a small adjustment while an enemy is attacking.
        float speedFraction = approach.sqrMagnitude <= 0.0001f
            ? Mathf.Min(0.35f, desired.magnitude)
            : Mathf.Min(1f, desired.magnitude);
        Vector2 direction = desired.normalized;
        if (navigation != null) direction = AlongWalls(position, direction);
        return direction * speedFraction;
    }

    // Head straight for the target while the way is open; follow the navigation route around walls otherwise.
    private Vector2 Route(Vector2 position, Vector2 approach)
    {
        if (Time.time >= nextSightCheck)
        {
            nextSightCheck = Time.time + SightCheckInterval;
            if (selfCollider != null) bodyRadius = selfCollider.bounds.extents.x;
            float distance = Vector2.Distance(target.position, position) - bodyRadius;
            // A wall close ahead starts routing, but only a clear line all the way to the target ends it,
            // so an enemy does not flip between the two beside a wall.
            routing = !CanPass(position, approach.normalized, routing ? distance : Mathf.Min(distance, RouteLookahead));
        }
        if (!routing) return approach;
        // A route takes a few frames to arrive. Until then keep the straight heading and slide along walls.
        Vector2 route = navigation.GetDirection(position);
        return route.sqrMagnitude > 0.0001f ? route.normalized * approach.magnitude : approach;
    }

    // True when the body can travel straight to the target, so a dash will not end in a wall.
    public bool HasClearLine(Vector2 position)
    {
        if (navigation == null || target == null) return true;
        if (selfCollider != null) bodyRadius = selfCollider.bounds.extents.x;
        Vector2 toTarget = (Vector2)target.position - position;
        float distance = toTarget.magnitude;
        return distance <= 0.0001f || CanPass(position, toTarget / distance, distance);
    }

    // Sweeps both sides of the body along a straight line.
    private bool CanPass(Vector2 from, Vector2 heading, float length)
    {
        Vector2 side = new Vector2(-heading.y, heading.x) * bodyRadius;
        for (float travelled = SightSampleSpacing; travelled < length + SightSampleSpacing; travelled += SightSampleSpacing)
        {
            Vector2 point = from + heading * Mathf.Min(travelled, length);
            if (!navigation.IsWalkable(point + side) || !navigation.IsWalkable(point - side)) return false;
            // A body wider than a cell could straddle a thin wall.
            if (bodyRadius > 0.5f && !navigation.IsWalkable(point)) return false;
        }
        return true;
    }

    // Pressing into a wall leaves only the sideways part of the speed. Drop the blocked axis instead
    // and run along the wall at full speed.
    private Vector2 AlongWalls(Vector2 position, Vector2 direction)
    {
        if (Fits(position + direction * WallProbe)) return direction;
        Vector2 alongX = new Vector2(Mathf.Sign(direction.x), 0f);
        Vector2 alongY = new Vector2(0f, Mathf.Sign(direction.y));
        bool openX = Mathf.Abs(direction.x) > 0.05f && Fits(position + alongX * WallProbe);
        bool openY = Mathf.Abs(direction.y) > 0.05f && Fits(position + alongY * WallProbe);
        if (openX && openY) return Mathf.Abs(direction.x) >= Mathf.Abs(direction.y) ? alongX : alongY;
        if (openX) return alongX;
        if (openY) return alongY;
        // Facing a wall head-on: step sideways.
        Vector2 left = new Vector2(-direction.y, direction.x);
        if (Fits(position + left * WallProbe)) return left;
        if (Fits(position - left * WallProbe)) return -left;
        // Boxed in or already overlapping a wall: let physics resolve it.
        return direction;
    }

    private bool Fits(Vector2 center)
    {
        float extent = Mathf.Max(0f, bodyRadius - BodySkin);
        return navigation.IsWalkable(center + new Vector2(extent, extent)) &&
            navigation.IsWalkable(center + new Vector2(-extent, extent)) &&
            navigation.IsWalkable(center + new Vector2(extent, -extent)) &&
            navigation.IsWalkable(center + new Vector2(-extent, -extent)) &&
            (bodyRadius <= 0.5f || navigation.IsWalkable(center));
    }

    private Vector2 Separation(Vector2 position)
    {
        if (selfCollider == null || separationRadius <= 0f || separationWeight <= 0f)
            return Vector2.zero;
        int count = Physics2D.OverlapCircle(position, separationRadius, enemyFilter, neighbours);
        Vector2 result = Vector2.zero;
        for (int i = 0; i < count; i++)
        {
            Collider2D other = neighbours[i];
            if (other == null || other == selfCollider ||
                (selfCollider.attachedRigidbody != null &&
                 other.attachedRigidbody == selfCollider.attachedRigidbody)) continue;
            Vector2 otherPosition = other.attachedRigidbody != null
                ? other.attachedRigidbody.position : (Vector2)other.transform.position;
            Vector2 away = position - otherPosition;
            float distance = away.magnitude;
            // A collider edge can overlap the query while its center is outside the radius.
            if (distance >= separationRadius) continue;
            if (distance <= 0.0001f)
            {
                int sign = self.GetInstanceID() < other.GetInstanceID() ? -1 : 1;
                away = new Vector2(sign, 0f);
                distance = 0f;
            }
            else away /= distance;
            result += away * (1f - distance / separationRadius);
        }
        return Vector2.ClampMagnitude(result, 1f);
    }
}
