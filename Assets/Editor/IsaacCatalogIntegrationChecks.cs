using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]public static class IsaacCatalogIntegrationChecks
{
    const string Key="Rotline.IsaacCatalogIntegrationChecks";const BindingFlags Flags=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static bool started,errors;static int checks;static double next;static IEnumerator cases;
    static SurvivalRunController run;static PlayerItemInventory inventory;static PlayerCombatController combat;static IsaacPassiveRuntime passive;static IsaacContentManifest manifest;static ItemCatalog catalog;
    static readonly List<string> selected=new();
    static IsaacCatalogIntegrationChecks(){if(!SessionState.GetBool(Key,false))return;BatchCheckGuard.RestoreProfile();next=EditorApplication.timeSinceStartup+2;Application.logMessageReceived+=Log;EditorApplication.update+=Tick;}
    public static void RunBatch()=>BatchCheckGuard.Run(Key,240,()=>{BatchCheckGuard.Gameplay();EditorApplication.isPlaying=true;});
    static void Log(string text,string trace,LogType kind){if(kind==LogType.Error||kind==LogType.Exception||kind==LogType.Assert)errors=true;}
    static void Tick()
    {
        if(!EditorApplication.isPlaying||EditorApplication.timeSinceStartup<next)return;
        try{if(!started){Prepare();cases=Cases();started=true;}if(!cases.MoveNext()){Need(!errors,"Strict zero Unity errors.");Finish(0);}}
        catch(Exception error){Debug.LogException(error);Finish(1);}
    }
    static void Prepare()
    {
        Call("Prepare");run=UnityEngine.Object.FindFirstObjectByType<SurvivalRunController>();inventory=run.Player.GetComponent<PlayerItemInventory>();combat=run.Player.GetComponent<PlayerCombatController>();passive=run.Player.GetComponent<IsaacPassiveRuntime>();
        manifest=AssetDatabase.LoadAssetAtPath<IsaacContentManifest>(IsaacContentAuthoring.ManifestPath);catalog=AssetDatabase.LoadAssetAtPath<ItemCatalog>(IsaacContentAuthoring.CatalogPath);manifest.ValidateFinal(catalog);
        Need(run.Definition.itemCatalog==catalog,"Saved run references exact permanent50 catalog.");
        Need(run.Definition.levelRewards.Length==4&&run.Definition.treasures.Length==4,"Original four level/four treasure arrays retained.");
        int treasure=0,level=0;var seen=new HashSet<ItemDefinition>();foreach(var reward in run.Definition.EnumerateTreasureRewards()){treasure++;if(reward.item!=null)Need(seen.Add(reward.item),"No duplicate treasure ticket.");}foreach(var reward in run.Definition.EnumerateLevelRewards())level++;
        Need(treasure==54&&level==5,"Catalog appends50 treasure entries and preserves legacy level pool.");
    }
    static IEnumerator Cases()
    {
        foreach(var entry in manifest.entries)
        {
            Reset();int changed=0;Action notify=()=>changed++;inventory.Changed+=notify;
            bool found=false;int choice=-1;
            for(int seed=0;seed<2000&&!found;seed++)
            {
                UnityEngine.Random.InitState(seed);run.QueueReward(true);
                if(run.State==SurvivalRunState.ChoosingReward&&seed>0)typeof(SurvivalRunController).GetMethod("ShowNextReward",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(run,null);
                for(int i=0;i<run.Choices.Count;i++)if(run.Choices[i].item==entry.item){choice=i;found=true;break;}
            }
            Need(found&&changed==0,"Actual random reward route exposes saved item without side effects "+entry.id);
            Need(run.ChooseReward(choice)&&changed==1,"Actual ChooseReward commits exactly once "+entry.id);inventory.Changed-=notify;
            Need(inventory.Count(entry.item)==1,"One source for selected permanent definition "+entry.id);
            if(entry.consumerFamily=="Passive"||entry.consumerFamily=="Companion")
            {var source=Source(entry.item);var receipt=Receipt(source.SourceId);Need(receipt!=null&&receipt.Status==ItemGrantStatus.Delivered&&receipt.OwnershipActive,"Actual grant-only reward delivers ownership "+entry.id);}
            for(int i=1;i<entry.maximumStacks;i++)Acquire(entry.item);
            Need(!inventory.CanAcquire(entry.item),"Selected saved item reaches declared cap "+entry.id);
            run.QueueReward(true);Need(!ContainsChoice(entry.item),"Actual offer excludes capped permanent item "+entry.id);
            if(run.Choices.Count>0)Need(run.ChooseReward(0),"Close arranged reward selection.");
            selected.Add(entry.id);yield return null;
        }
        Reset();var probe=(IsaacAdvancedProbe)Call("AddProbe");typeof(IsaacAdvancedChecks).GetField("probe",Flags).SetValue(null,probe);
        foreach(var entry in manifest.entries)Need(inventory.CanAcquire(entry.item)&&inventory.TryAcquire(entry.item,null,out _),"All50 simultaneous actual saved acquisition "+entry.id);
        Need(inventory.Items.Count==51,"All50 plus one observation probe owned.");
        var emissions=new List<CompanionEmissionObservation>();Action<CompanionEmissionObservation> capture=x=>emissions.Add(x);passive.CompanionEmitted+=capture;
        var engine=((AdvancedWeaponAttackRuntime)Runtime).Execution;var observations=new List<AttackObservation>();engine.Observed+=observations.Add;
        Call("Target",new Vector2(8,0),100000f,.4f);run.Health.Heal(float.MaxValue);Call("Shoot",1f,true);Call("Advance",1.7f);passive.CompanionEmitted-=capture;
        Need(State.Attacks.Count==1&&State.Hits.Count>0,"All50 actual attack damages with one OnAttack.");
        Need(emissions.Count==3&&emissions[0].Result.Admitted==9&&emissions[1].Result.Admitted==8&&emissions[2].Result.Admitted==8,"All50 actual Incubus+Twin Group9/8/8.");
        int bombs=State.Emits.FindAll(x=>x.OriginKind==CombatEventOrigin.Primary&&x.BodyKind==AttackBranchKind.Bomb).Count;
        int explosions=observations.FindAll(x=>x.Kind==AttackObservationKind.Explosion&&x.BodyKind==AttackBranchKind.Bomb).Count;
        Need(bombs==5&&explosions==5&&engine.ActiveBodyCount<=256,"All50 keeps five original bomb explosions and capacity256.");
        Call("Clear");Need(inventory.Items.Count==0&&passive.ActiveSpiders==0&&passive.CaptureCompanions().Count==0,"All50 removal cleans every source/companion.");
        Debug.Log("[IsaacCatalogIntegration] PASS actual saved50 simultaneous, Group9/8/8 and5/5 bombs.");
    }
    static void Reset()
    {
        if(run.State==SurvivalRunState.ChoosingReward&&run.Choices.Count>0)run.ChooseReward(0);
        Call("Clear");combat.EquipWeapon((WeaponAttackDefinition)Call("Weapon",new object[]{null}));run.Health.Heal(float.MaxValue);IsaacContentAuthoring.Set(passive,"encounterDamaged",false);IsaacContentAuthoring.Set(run.Health,"immuneUntil",0f);
        Need(run.IsRunning,"Controlled reward case returns to Running.");
    }
    static bool ContainsChoice(ItemDefinition item){foreach(var choice in run.Choices)if(choice.item==item)return true;return false;}
    static ItemAcquisition Source(ItemDefinition item){foreach(var source in inventory.Items)if(source.Definition==item)return source;throw new Exception(item.Id);}
    static ItemGrantReceipt Receipt(string id){foreach(var receipt in inventory.GrantReceipts)if(receipt.SourceId==id)return receipt;return null;}
    static ItemAcquisition Acquire(ItemDefinition item)=>(ItemAcquisition)Call("Acquire",item);
    static object Call(string name,params object[] args)=>typeof(IsaacAdvancedChecks).GetMethod(name,Flags).Invoke(null,args);
    static WeaponAttackRuntime Runtime=>(WeaponAttackRuntime)typeof(IsaacAdvancedChecks).GetProperty("RuntimeBase",Flags).GetValue(null);
    static IsaacAdvancedProbe.State State=>(IsaacAdvancedProbe.State)typeof(IsaacAdvancedChecks).GetProperty("State",Flags).GetValue(null);
    static void Need(bool value,string message){checks++;if(!value)throw new InvalidOperationException(message);}
    static void Finish(int code)
    {EditorApplication.update-=Tick;Application.logMessageReceived-=Log;Runtime?.CancelAttack();Directory.CreateDirectory("Logs");File.WriteAllText("Logs/IsaacCatalogIntegration-observations.json",JsonUtility.ToJson(new ContentIntegrationResult{ExitCode=code,Assertions=checks,Selected=selected.ToArray()},true));Debug.Log("[IsaacCatalogIntegration] "+checks+" assertions; "+selected.Count+"/50 actual reward selections; exit "+code);BatchCheckGuard.Finish(Key,code);}
}
[Serializable]public sealed class ContentIntegrationResult{public int ExitCode,Assertions;public string[] Selected;}
