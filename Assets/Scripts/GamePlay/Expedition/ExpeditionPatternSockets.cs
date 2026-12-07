using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

// Optional authored feature locations on the selected pattern. Later stages own behavior.
[DisallowMultipleComponent]
public sealed class ExpeditionPatternSockets : MonoBehaviour
{
    [SerializeField] private Transform[] meteorPoints = Array.Empty<Transform>();
    [SerializeField] private Tilemap floodChannel;
    [SerializeField] private Transform[] floodBypass = Array.Empty<Transform>();
    [SerializeField] private Transform colonyHealing;
    [SerializeField] private Transform colonyMovement;
    [SerializeField] private Transform colonyRanged;

    public IReadOnlyList<Transform> MeteorPoints => meteorPoints;
    public Tilemap FloodChannel => floodChannel;
    public IReadOnlyList<Transform> FloodBypass => floodBypass;
    public Transform ColonyHealing => colonyHealing;
    public Transform ColonyMovement => colonyMovement;
    public Transform ColonyRanged => colonyRanged;
}
