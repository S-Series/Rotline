using UnityEngine;
using UnityEngine.Tilemaps;

public sealed class NavigationService : MonoBehaviour
{
    [Header("Tilemaps")]

    [SerializeField]
    private Tilemap groundTilemap;

    [SerializeField]
    private Tilemap obstacleTilemap;


    [Header("Target")]

    [SerializeField]
    private Transform target;


    private NavigationGrid navigationGrid;
    private FlowField flowField;
    private ExpeditionMap expeditionMap;
    private ExpeditionNavigation expeditionNavigation;

    private Vector3Int lastTargetCell;

    private bool hasTargetCell;


    private void Awake()
    {
        if (expeditionNavigation == null && navigationGrid == null) BuildNavigation();
    }


    private void Update()
    {
        UpdateTarget();
    }


    private void BuildNavigation()
    {
        if (groundTilemap == null)
        {
            Debug.LogError(
                $"{name}: Ground Tilemap이 설정되지 않았습니다.",
                this
            );

            return;
        }


        navigationGrid =
            new NavigationGrid(
                groundTilemap,
                obstacleTilemap,
                expeditionMap != null ? expeditionMap.IsTerrainWalkable : null
            );

        flowField =
            new FlowField(
                navigationGrid
            );


        hasTargetCell = false;
    }


    private void UpdateTarget()
    {
        if (expeditionNavigation != null)
        {
            if (target != null) expeditionNavigation.Update(target.position);
            return;
        }
        if (target == null ||
            navigationGrid == null ||
            flowField == null)
        {
            return;
        }


        Vector3Int targetCell =
            navigationGrid.WorldToCell(
                target.position
            );


        if (hasTargetCell &&
            targetCell == lastTargetCell)
        {
            return;
        }


        RebuildFlowField(targetCell);
    }


    private void RebuildFlowField(
        Vector3Int targetCell)
    {
        if (!flowField.Build(targetCell))
            return;


        lastTargetCell =
            flowField.TargetCell;

        hasTargetCell = true;
    }


    public void SetTarget(Transform newTarget)
    {
        target = newTarget;

        hasTargetCell = false;

        UpdateTarget();
    }


    public Vector2 GetDirection(
        Vector2 worldPosition)
    {
        if (expeditionNavigation != null)
            return target != null ? expeditionNavigation.GetDirection(worldPosition, target.position) : Vector2.zero;
        if (navigationGrid == null ||
            flowField == null ||
            target == null)
        {
            return Vector2.zero;
        }


        Vector3Int currentCell =
            navigationGrid.WorldToCell(
                worldPosition
            );


        // Player와 같은 Cell에 들어온 경우
        // 실제 Player 위치를 향하게 한다.
        if (flowField.HasTarget &&
            currentCell ==
            flowField.TargetCell)
        {
            return
                ((Vector2)target.position -
                 worldPosition)
                .normalized;
        }


        if (!navigationGrid.TryGetCell(
                currentCell,
                out NavigationCell cell))
        {
            return Vector2.zero;
        }


        if (!cell.IsWalkable)
            return Vector2.zero;


        return cell.Direction;
    }


    public void RefreshGrid()
    {
        if (expeditionNavigation != null)
        {
            expeditionNavigation = new ExpeditionNavigation(expeditionMap);
            return;
        }
        if (navigationGrid == null)
            return;


        navigationGrid.Build();

        hasTargetCell = false;

        UpdateTarget();
    }

    public bool TryBindExpeditionMap(ExpeditionMap map)
    {
        if (map == null || !map.IsReady || map.Ground == null || map.Ground != groundTilemap) return false;
        if (expeditionMap == map && (navigationGrid != null || expeditionNavigation != null)) return true;
        expeditionMap = map;
        if (map.GroundMode == ExpeditionGroundMode.Ellipse)
        {
            navigationGrid = null;
            flowField = null;
            expeditionNavigation = new ExpeditionNavigation(map);
        }
        else
        {
            expeditionNavigation = null;
            BuildNavigation();
        }
        UpdateTarget();
        return true;
    }

    public bool IsWalkable(Vector2 position)
    {
        if (expeditionNavigation != null) return expeditionNavigation.IsWalkable(position);
        return navigationGrid != null &&
            navigationGrid.TryGetCell(navigationGrid.WorldToCell(position), out var cell) && cell.IsWalkable;
    }
}
