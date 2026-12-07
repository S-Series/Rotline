using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

[DefaultExecutionOrder(-500)]
public sealed class AlphaArena : MonoBehaviour
{
    [SerializeField] private Tilemap ground;
    [SerializeField] private Tilemap obstacles;
    public readonly List<Vector2> Centers = new();
    [SerializeField] private GameObject[] gates;
    [SerializeField] private Transform treasureMarker;
    [SerializeField] private Transform shopMarker;
    [SerializeField] private Sprite tileSprite;
    private Tile floor;
    private Tile wall;
    public int RoomCount => Centers.Count;
    public bool IsDoorOpen(int room) => room >= 0 && gates != null && room < gates.Length && !gates[room].activeSelf;
    public Rect RoomBounds(int room) => new Rect(Centers[room] - new Vector2(10, 7), new Vector2(20, 14));
    private void Awake()
    {
        bool expedition = AlphaSession.Active && AlphaSession.Expedition;
        if (gates != null) foreach (var gate in gates) if (gate != null) gate.SetActive(expedition);
        if (treasureMarker != null) treasureMarker.gameObject.SetActive(expedition);
        if (shopMarker != null) shopMarker.gameObject.SetActive(expedition);
        if (!expedition) return;
        Generate(AlphaSession.Seed);
    }
    public void Generate(int seed)
    {
        var random = new System.Random(seed);
        if (gates == null || gates.Length != 4 || System.Array.Exists(gates, gate => gate == null) || treasureMarker == null || shopMarker == null || tileSprite == null)
            throw new InvalidOperationException("AlphaArena needs four authored doors, treasure/shop markers and a tile sprite.");
        if (floor != null) Destroy(floor);
        if (wall != null) Destroy(wall);
        floor = ScriptableObject.CreateInstance<Tile>(); floor.sprite = tileSprite; floor.color = new Color(0.12f, 0.2f, 0.2f); floor.colliderType = Tile.ColliderType.None;
        wall = ScriptableObject.CreateInstance<Tile>(); wall.sprite = tileSprite; wall.color = new Color(0.28f, 0.4f, 0.38f); wall.colliderType = Tile.ColliderType.Grid;
        ground.ClearAllTiles(); obstacles.ClearAllTiles();
        Centers.Clear(); Centers.Add(Vector2.zero);
        for (int i = 1; i < 5; i++) Centers.Add(Centers[i - 1] + (random.Next(2) == 0 ? Vector2.right * 30 : Vector2.up * 24));
        treasureMarker.position = Centers[1] + Vector2.one * 0.5f;
        shopMarker.position = Centers[3] + Vector2.one * 0.5f;
        treasureMarker.gameObject.SetActive(true); shopMarker.gameObject.SetActive(true);
        var cells = new HashSet<Vector3Int>();
        foreach (var center in Centers)
            for (int x = -11; x <= 11; x++) for (int y = -8; y <= 8; y++) cells.Add(new Vector3Int((int)center.x + x, (int)center.y + y));
        for (int i = 1; i < Centers.Count; i++)
        {
            Vector2 delta = Centers[i] - Centers[i - 1];
            Vector2 direction = delta.normalized;
            for (int step = 0; step <= (int)delta.magnitude; step++)
                for (int width = -1; width <= 1; width++)
                {
                    Vector2 point = Centers[i - 1] + direction * step + new Vector2(-direction.y, direction.x) * width;
                    cells.Add(new Vector3Int(Mathf.RoundToInt(point.x), Mathf.RoundToInt(point.y)));
                }
            Vector2 midpoint = (Centers[i] + Centers[i - 1]) * 0.5f + Vector2.one * 0.5f;
            var gate = gates[i - 1]; gate.transform.position = midpoint;
            gate.transform.rotation = Quaternion.Euler(0, 0, direction.x > 0 ? 0 : 90);
            gate.SetActive(true);
        }
        Vector3Int[] directions = { Vector3Int.left, Vector3Int.right, Vector3Int.up, Vector3Int.down };
        foreach (var cell in cells)
        {
            ground.SetTile(cell, floor);
            foreach (var direction in directions) if (!cells.Contains(cell + direction)) obstacles.SetTile(cell + direction, wall);
        }
        ground.CompressBounds(); obstacles.CompressBounds();
    }
    public void OpenDoor(int room) { if (room >= 0 && gates != null && room < gates.Length) gates[room].SetActive(false); }
    private void OnDestroy() { if (floor != null) Destroy(floor); if (wall != null) Destroy(wall); }
}
