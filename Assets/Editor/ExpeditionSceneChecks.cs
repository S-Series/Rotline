using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using UnityEngine.UI;
using Object = UnityEngine.Object;

[InitializeOnLoad]
public static class ExpeditionSceneChecks
{
    const string Key = "Rotline.ExpeditionSceneChecks";
    const string ScenePath = "Assets/Scenes/OvalExpedition.unity";
    static readonly Vector3Int[] steps = { Vector3Int.left,Vector3Int.right,Vector3Int.up,Vector3Int.down };
    static readonly Stack<IEnumerator> pending = new();
    static int phase, assertions, matrix, physical, shots;
    static bool errors;
    static double next;
    static Mouse mouse;
    static Keyboard keyboard;
    static InputSettings savedSettings;
    static WeaponAttackRuntime weapon;

    static ExpeditionSceneChecks()
    {
        if(!SessionState.GetBool(Key,false))return;
        BatchCheckGuard.RestoreProfile(); next=EditorApplication.timeSinceStartup+2;
        Application.logMessageReceived+=OnLog; EditorApplication.update+=Tick;
    }

    public static void RunBatch() => BatchCheckGuard.Run(Key,120,()=>
    {
        EditorSceneManager.OpenScene(ScenePath);
        var map=Find<ExpeditionMap>();
        if(!map.TryValidateAllPatterns(42,out int count,out string error)||count!=81)throw new InvalidOperationException(error);
        var nests=map.GetComponentsInChildren<ExpeditionPatternSockets>(true).GroupBy(pattern=>pattern.transform.parent).ToArray();
        if(nests.Length!=4 || nests.Any(nest=>nest.Count()!=3 || !PrefabUtility.IsPartOfPrefabInstance(nest.Key.gameObject)))
            throw new InvalidOperationException("Each saved nest must be a prefab instance with three authored patterns.");
        SessionState.SetInt(Key+".matrix",count);
        SessionState.SetString(Key+".terrain",Fingerprint(map));
        BatchCheckGuard.Menu(); EditorApplication.isPlaying=true;
    });

    static void Tick()
    {
        if(!EditorApplication.isPlaying || EditorApplication.timeSinceStartup<next)return;
        try
        {
            if(phase==0)
            {
                var menu=Find<AlphaMainMenu>(); menu.Show("select");
                menu.ToggleMode(); Need(((Text)Get(menu,"modeLabel")).text.Contains("무작위 방"),"Legacy expedition entry retained.");
                menu.ToggleMode(); Need(((Text)Get(menu,"modeLabel")).text.Contains("타원 전장"),"Actual menu exposes the oval expedition.");
                menu.Launch(); phase++; next=EditorApplication.timeSinceStartup+1;return;
            }
            if(phase==1){pending.Push(Cases());phase++;}
            if(pending.Count==0){Need(!errors,"No Unity errors.");Finish(0);return;}
            var step=pending.Peek();
            if(!step.MoveNext()){(pending.Pop() as IDisposable)?.Dispose();return;}
            if(step.Current is IEnumerator child)pending.Push(child);
            else if(step.Current is float delay)next=EditorApplication.timeSinceStartup+delay;
        }
        catch(Exception error){Debug.LogException(error);Finish(1);}
    }

    static IEnumerator Cases()
    {
        matrix=SessionState.GetInt(Key+".matrix",0);
        var runtime=Find<ExpeditionScene>(); var run=Find<SurvivalRunController>(); var map=runtime.Map;
        Need(SceneManager.GetActiveScene().path==ScenePath && run.IsRunning && runtime.IsReady && map.Seed==AlphaSession.Seed,"Menu creates a ready seeded oval run.");
        Need(Object.FindAnyObjectByType<AlphaArena>(FindObjectsInactive.Include)==null,"No legacy generator or boss route in the new scene.");
        Need(matrix==81 && Fingerprint(map)==SessionState.GetString(Key+".terrain",""),"All authored permutations validate in edit mode and Play preserves every ground/obstacle/channel tile.");
        Need(map.Boundary.Bounds.size==new Vector2(100,60) && map.StartPosition==Vector2.zero && map.ReturnPosition!=map.ShopPosition,"Saved field and central anchors match the design.");
        var navigation=Find<NavigationService>(); var corruption=Find<CorruptionField>();
        Need(ReferenceEquals(Get(corruption,"expeditionMap"),map) && navigation.IsWalkable(map.StartPosition) && corruption.CorruptedCellCount>=4,"Corruption loaded the saved seeds after binding the same ready map as navigation.");
        Need(run.Player.GetComponent<IsaacPassiveRuntime>().CounterValidationError==null,"The player has the saved passive service and valid counter assets.");
        var spawner=Find<SpawnDirector>(); spawner.SuspendSpawning=true;spawner.ClearEnemies();AlphaHostileShots.Instance.Clear();
        var original=Signature(map); var seed=map.Seed;
        AuditPhysical(map,run.Player.GetComponent<BoxCollider2D>());
        Need(Fingerprint(map)==SessionState.GetString(Key+".terrain",""),"Physics matrix left saved tile contents intact.");
        foreach(ExpeditionNestId id in Enum.GetValues(typeof(ExpeditionNestId)))
        {
            map.TryGetNest(id,out var nest);var layer=nest.PatternRoot.GetComponentInChildren<TilemapCollider2D>().GetComponent<Tilemap>();
            Vector2 wall=layer.GetCellCenterWorld(Occupied(layer).First());
            corruption.Seed(wall);
            Need(!navigation.IsWalkable(wall)&&!corruption.IsCorrupted(wall)&&map.IsReachable(nest.SafeDrop),"Selected walls are shared by navigation and corruption.");
        }
        var elapsed=typeof(SurvivalRunController).GetField("<Elapsed>k__BackingField",BindingFlags.Instance|BindingFlags.NonPublic);
        elapsed.SetValue(run,run.Definition.durationSeconds+1f);yield return .15f;
        Need(run.IsRunning && run.Stage==1,"Stage 2 retains exploration at the old time limit and leaves phase changes to the next stage.");
        elapsed.SetValue(run,0f);

        int character=AlphaSession.CharacterIndex;
        AlphaSession.Begin(character,false,seed);SceneManager.LoadScene(ExpeditionScene.SceneName);yield return .8f;
        map=Find<ExpeditionMap>();Need(map.Seed==seed && Signature(map)==original,"Reload with the same seed preserves all 4 pattern and 16 slot choices.");
        int another=seed==1?412:1;
        AlphaSession.Begin(character,false,another);SceneManager.LoadScene(ExpeditionScene.SceneName);yield return .8f;
        map=Find<ExpeditionMap>();Need(map.Seed==another && Signature(map)!=original,"A second seed changes a saved layout selection.");
        spawner=Find<SpawnDirector>();spawner.SuspendSpawning=true;spawner.ClearEnemies();AlphaHostileShots.Instance.Clear();
        run=Find<SurvivalRunController>();
        yield return CheckInputAndUI(run);
        yield return CaptureTours(map,run.Player);
    }

    static void AuditPhysical(ExpeditionMap map,BoxCollider2D player)
    {
        Vector2 size=Vector2.Scale(player.size,player.transform.lossyScale);
        Need(size==Vector2.one,"Audit uses the actual 1x1 player collider from the new scene.");
        int world=1<<LayerMask.NameToLayer("World");
        var nests=map.transform.GetComponentsInChildren<ExpeditionPatternSockets>(true).GroupBy(v=>v.transform.parent).Select(g=>g.ToArray()).ToArray();
        Need(nests.Length==4 && nests.All(n=>n.Length==3),"Four loaded nests each contain three actual authored patterns.");
        var original=nests.SelectMany(n=>n).Where(p=>p.gameObject.activeSelf).ToArray();
        var ground=map.Ground;
        var cells=Occupied(ground).ToArray();
        Need(cells.Length==4716,"The painted ellipse contains 4,716 saved floor cells.");
        try
        {
            for(int a=0;a<3;a++)for(int b=0;b<3;b++)for(int c=0;c<3;c++)for(int d=0;d<3;d++)
            {
                var selected=new[]{nests[0][a],nests[1][b],nests[2][c],nests[3][d]};
                foreach(var variant in nests.SelectMany(x=>x))variant.gameObject.SetActive(selected.Contains(variant));
                foreach(var pattern in selected)pattern.GetComponentInChildren<TilemapCollider2D>().ProcessTilemapChanges();
                Physics2D.SyncTransforms();
                var open=cells.Where(cell=>!Physics2D.OverlapBox(ground.GetCellCenterWorld(cell),size,0,world)).ToHashSet();
                var reachable=Flood(open,ground.WorldToCell(map.StartPosition));
                CheckAnchor(map.ReturnAnchor,reachable,ground,size,world);
                CheckAnchor(map.ShopAnchor,reachable,ground,size,world);
                foreach(var pattern in selected)
                {
                    var root=pattern.transform;
                    var entry=root.Find("Entry");var core=root.Find("Core");var drop=root.Find("Drop");
                    CheckAnchor(entry,reachable,ground,size,world);
                    var center=(Vector2)root.parent.position;
                    var local=open.Where(cell=>{Vector2 delta=(Vector2)ground.GetCellCenterWorld(cell)-center;return Mathf.Abs(delta.x)<10&&Mathf.Abs(delta.y)<7;}).ToHashSet();
                    var inside=Flood(local,ground.WorldToCell(entry.position));
                    CheckAnchor(core,inside,ground,size,world);CheckAnchor(drop,inside,ground,size,world);
                    foreach(Transform p in root.Find("Reinforcements"))CheckAnchor(p,inside,ground,size,world);
                    foreach(Transform p in root.Find("Detour Candidates"))CheckAnchor(p,inside,ground,size,world);
                    foreach(var p in pattern.MeteorPoints)CheckAnchor(p,inside,ground,size,world);
                    foreach(var p in new[]{pattern.ColonyHealing,pattern.ColonyMovement,pattern.ColonyRanged})
                        if(p!=null)CheckAnchor(p,inside,ground,size,world);
                    if(pattern.FloodChannel!=null)
                    {
                        var bypass=pattern.FloodBypass;
                        var channel=Occupied(pattern.FloodChannel).Select(cell=>ground.WorldToCell(pattern.FloodChannel.GetCellCenterWorld(cell))).ToHashSet();
                        // Treat water as closed for the bypass check. With a 1x1 collider, exclude adjacent cells as well.
                        var dry=local.Where(cell=>!channel.Any(water=>Mathf.Abs(cell.x-water.x)<=1&&Mathf.Abs(cell.y-water.y)<=1)).ToHashSet();
                        var around=Flood(dry,ground.WorldToCell(entry.position));
                        foreach(var point in bypass)CheckAnchor(point,around,ground,size,world);
                        CheckAnchor(core,around,ground,size,world);CheckAnchor(drop,around,ground,size,world);
                    }
                }
                foreach(var group in map.transform.Find("Reward Slot Candidates").Cast<Transform>())
                    foreach(Transform point in group)CheckAnchor(point,reachable,ground,size,world);
                physical++;
            }
        }
        finally
        {
            foreach(var variant in nests.SelectMany(x=>x))variant.gameObject.SetActive(original.Contains(variant));
            Physics2D.SyncTransforms();
        }
        Need(physical==81,"All 81 combinations pass actual World colliders and real player box dimensions.");
        foreach(Vector2 axis in new[]{Vector2.left,Vector2.right,Vector2.up,Vector2.down})
            Need(Physics2D.BoxCast(Vector2.zero,size,0,axis,60,world).collider!=null,"Outer rim blocks the player box in each cardinal direction.");
    }

    static HashSet<Vector3Int> Flood(HashSet<Vector3Int> cells,Vector3Int start)
    {
        var visited=new HashSet<Vector3Int>();var queue=new Queue<Vector3Int>();
        if(cells.Contains(start)){visited.Add(start);queue.Enqueue(start);}
        while(queue.Count>0)
        {
            var current=queue.Dequeue();
            foreach(var step in steps){var next=current+step;if(cells.Contains(next)&&visited.Add(next))queue.Enqueue(next);}
        }
        return visited;
    }
    static void CheckAnchor(Transform point,HashSet<Vector3Int> reachable,Tilemap ground,Vector2 size,int world)
    {
        var cell=ground.WorldToCell(point.position);Vector2 from=ground.GetCellCenterWorld(cell);Vector2 delta=(Vector2)point.position-from;
        Need(reachable.Contains(cell) && !Physics2D.OverlapBox(point.position,size,0,world) &&
            (delta.sqrMagnitude<.0001f || !Physics2D.BoxCast(from,size,0,delta.normalized,delta.magnitude,world).collider),
            $"Actual player box reaches {point.parent.name}/{point.name} at {point.position}.");
    }

    static IEnumerator CheckInputAndUI(SurvivalRunController run)
    {
        var player=run.Player; var combat=player.GetComponent<PlayerCombatController>();
        var modes=player.GetComponent<PlayerModeController>();var purification=player.GetComponent<PlayerPurificationController>();
        var owner=run.GetComponent<AlphaRunController>(); var view=(AlphaSystemView)Get(owner,"ui");
        savedSettings=InputSystem.settings;InputSystem.settings=Object.Instantiate(savedSettings);
        InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
        InputSystem.settings.editorInputBehaviorInPlayMode=InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        mouse=InputSystem.AddDevice<Mouse>();keyboard=InputSystem.AddDevice<Keyboard>();
        combat.EquipWeapon(AssetDatabase.LoadAssetAtPath<WeaponAttackDefinition>("Assets/Data/CombatExamples/Weapon_Projectile.asset"));
        modes.SetMode(PlayerMode.Combat); ObserveWeapon(combat);
        Vector2 target=(Vector2)player.transform.position+Vector2.right*2;
        Aim(target,false);yield return 1.15f;
        Need(shots>0&&!AppRoot.Instance.Input.PrimaryHeld,"Normal attacks remain automatic with mouse aim and no LMB.");
        int total=purification.Field.TotalPurifiedCells;
        purification.Field.Seed(target);Aim(target,false,UnityEngine.InputSystem.Key.E);yield return .2f;Aim(target,false);yield return 1.1f;
        Need(modes.CurrentMode==PlayerMode.Purification && purification.Field.TotalPurifiedCells>total&&!AppRoot.Instance.Input.PrimaryHeld,"Actual E and aim purify automatically with no LMB.");
        Aim(target,false,UnityEngine.InputSystem.Key.Q);yield return .15f;Aim(target,false);
        combat.EquipWeapon(AssetDatabase.LoadAssetAtPath<WeaponAttackDefinition>("Assets/Data/CombatExamples/Weapon_ChargedBeam.asset"));
        ObserveWeapon(combat);yield return WaitUntilChargeReady();
        Aim(target,true);yield return .4f;Need(weapon.IsCharging&&shots==0,"LMB hold charges the saved beam.");
        Aim(target,true,UnityEngine.InputSystem.Key.F);yield return .2f;
        Need(weapon.IsCharging&&shots==0&&run.IsRunning,"Interact on unfinished hub markers does not seize the primary charge.");
        owner.OpenPage("inventory");yield return .25f;
        Need(!weapon.IsCharging&&shots==0&&run.State==SurvivalRunState.SystemMenu,"Equipment entry cancels charge before release.");
        Aim(target,false);yield return .15f;
        var inventory=player.GetComponent<PlayerItemInventory>();
        // Real saved definitions, spot-check only the bindings on this new scene.
        foreach(var source in inventory.Items.ToArray())inventory.RemoveSource(source.SourceId);
        combat.EquipWeapon(AssetDatabase.LoadAssetAtPath<WeaponAttackDefinition>("Assets/Data/CombatExamples/Weapon_Projectile.asset"));
        var items=run.Definition.itemCatalog.Entries.Select(e=>e.item).ToArray();
        foreach(var item in items)Need(inventory.TryAcquire(item,null,out _),"Saved definition acquires in the new scene: "+item.Id);
        var nextButton=(Button)Get(view,"inventoryNext"); var page=(Text)Get(view,"inventoryPageLabel"); var detail=(Text)Get(view,"inventoryDetails");
        Need(page.text=="1/6"&&nextButton.onClick.GetPersistentTarget(0)==view,"New authored pagination displays actual data and binds the saved event.");
        nextButton.onClick.Invoke();var row=((Button[])Get(view,"inventoryRowButtons"))[1];row.onClick.Invoke();
        Need(page.text=="2/6"&&detail.text==items[10].DisplayName+" ×1\n"+items[10].Description,"New scene row event opens the full permanent description.");
        Capture(Camera.main,"OvalEquipment",null);
        foreach(var source in inventory.Items.ToArray())inventory.RemoveSource(source.SourceId);
        Need(page.text=="0/0","Removal updates the authored browser.");
        ((Button)Get(view,"backButton")).onClick.Invoke();yield return .2f;
        Need(run.IsRunning && !combat.IsCharging,"Saved Back restores running without charge leakage.");
        combat.EquipWeapon(AssetDatabase.LoadAssetAtPath<WeaponAttackDefinition>("Assets/Data/CombatExamples/Weapon_ChargedBeam.asset"));
        ObserveWeapon(combat); Aim(target,false); yield return WaitUntilChargeReady();
        Aim(target,true); yield return .45f;
        Need(weapon.IsCharging && shots==0,"A fresh press after returning from equipment starts a new charge.");
        Aim(target,false);yield return .2f;
        Need(shots==1,"A fresh release emits one charged attack after closing the menu.");
    }

    static IEnumerator WaitUntilChargeReady()
    {
        double deadline=EditorApplication.timeSinceStartup+3;
        while(!weapon.CanBeginChargeInput && EditorApplication.timeSinceStartup<deadline)yield return .05f;
        Need(weapon.CanBeginChargeInput,"The saved charge weapon is out of its inherited attack cooldown.");
    }

    static IEnumerator CaptureTours(ExpeditionMap map,PlayerCharacter player)
    {
        player.GetComponent<PlayerMovement>().enabled=false;
        foreach(ExpeditionNestId id in Enum.GetValues(typeof(ExpeditionNestId)))
        {
            map.TryGetNest(id,out var nest);player.transform.position=nest.Core;
            yield return .55f;Capture(Camera.main,"Oval"+id,null);
        }
        player.transform.position=map.StartPosition;
        yield return .55f;Capture(Camera.main,"OvalHub",null);
        var canvases=Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None).Where(x=>x.enabled).ToArray();
        foreach(var canvas in canvases)canvas.enabled=false;
        try{Capture(Camera.main,"OvalOverview",34);}
        finally{foreach(var canvas in canvases)canvas.enabled=true;}
    }

    static void Capture(Camera camera,string name,float? size)
    {
        var target=new RenderTexture(1280,720,24);var image=new Texture2D(1280,720,TextureFormat.RGB24,false);
        var prior=camera.targetTexture;var active=RenderTexture.active;float zoom=camera.orthographicSize;
        var pixelPerfect=camera.GetComponents<Behaviour>().FirstOrDefault(x=>x.GetType().Name=="PixelPerfectCamera");
        bool pixelEnabled=pixelPerfect!=null&&pixelPerfect.enabled;
        try
        {
            if(size.HasValue){if(pixelPerfect!=null)pixelPerfect.enabled=false;camera.orthographicSize=size.Value;}
            camera.targetTexture=target;Canvas.ForceUpdateCanvases();camera.Render();RenderTexture.active=target;
            image.ReadPixels(new Rect(0,0,1280,720),0,0);image.Apply();Directory.CreateDirectory("Logs");File.WriteAllBytes("Logs/"+name+".png",image.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture=prior;RenderTexture.active=active;camera.orthographicSize=zoom;if(pixelPerfect!=null)pixelPerfect.enabled=pixelEnabled;
            target.Release();Object.Destroy(target);Object.Destroy(image);
        }
    }
    static string Signature(ExpeditionMap map)=>string.Join("|",Enum.GetValues(typeof(ExpeditionNestId)).Cast<ExpeditionNestId>().Select(id=>{map.TryGetNest(id,out var n);return n.PatternId;})
        .Concat(Enum.GetValues(typeof(ExpeditionSlotId)).Cast<ExpeditionSlotId>().Select(id=>{map.TryGetSlot(id,out var p);return p.CandidateId;})));
    static string Fingerprint(ExpeditionMap map)=>string.Join(";",map.GetComponentsInChildren<Tilemap>(true).Where(t=>t.name!="Corruption Tilemap").Select(t=>t.name+":"+
        string.Join(",",Occupied(t).Select(cell=>cell+"="+t.GetTile(cell).name+"/"+t.GetColor(cell)))));
    static IEnumerable<Vector3Int> Occupied(Tilemap map)
    {
        foreach(var cell in map.cellBounds.allPositionsWithin)
            if(map.HasTile(cell))yield return cell;
    }
    static T Find<T>() where T:Component=>Object.FindFirstObjectByType<T>(FindObjectsInactive.Include);
    static object Get(object obj,string name)=>obj.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(obj);
    static void Need(bool condition,string message){assertions++;if(!condition)throw new InvalidOperationException(message);}
    static void ObserveWeapon(PlayerCombatController combat){if(weapon!=null)weapon.AttackActiveStarted-=Count;weapon=(WeaponAttackRuntime)Get(combat,"weaponRuntime");shots=0;weapon.AttackActiveStarted+=Count;}
    static void Count(AttackSnapshot snapshot)=>shots++;
    static void Aim(Vector2 point,bool held,params UnityEngine.InputSystem.Key[] keys)
    {
        var state=new MouseState{position=Camera.main.WorldToScreenPoint(point)};if(held)state=state.WithButton(MouseButton.Left);
        InputSystem.QueueStateEvent(mouse,state);InputSystem.QueueStateEvent(keyboard,new KeyboardState(keys));
    }
    static void OnLog(string message,string stack,LogType type){if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert)errors=true;}
    static void Finish(int code)
    {
        Application.logMessageReceived-=OnLog;EditorApplication.update-=Tick;
        if(weapon!=null)weapon.AttackActiveStarted-=Count;
        if(mouse!=null)InputSystem.RemoveDevice(mouse);if(keyboard!=null)InputSystem.RemoveDevice(keyboard);
        if(savedSettings!=null){var transient=InputSystem.settings;InputSystem.settings=savedSettings;Object.DestroyImmediate(transient);}
        Debug.Log($"[ExpeditionSceneChecks] Assertions={assertions}; saved matrix={matrix}; physics matrix={physical}; exit={code}.");
        BatchCheckGuard.Finish(Key,code);
    }
}
