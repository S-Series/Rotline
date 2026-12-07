using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

[InitializeOnLoad]public static class IsaacContentChecks
{
    const string Key="Rotline.IsaacContentChecks";const BindingFlags Static=BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
    static bool started,errors;static double next;static int assertions;static IEnumerator cases;
    static SurvivalRunController run;static PlayerItemInventory inventory;static PlayerCombatController combat;static IsaacPassiveRuntime passive;
    static IsaacContentManifest manifest;static ItemCatalog catalog;static WeaponAttackDefinition sword;static readonly List<ContentObservation> records=new();
    static IsaacContentChecks(){if(!SessionState.GetBool(Key,false))return;BatchCheckGuard.RestoreProfile();next=EditorApplication.timeSinceStartup+2;EditorApplication.update+=Tick;Application.logMessageReceived+=OnLog;}
    public static void RunBatch()=>BatchCheckGuard.Run(Key,180,()=>{BatchCheckGuard.Gameplay();EditorApplication.isPlaying=true;});
    static void OnLog(string message,string trace,LogType type){if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert)errors=true;}
    static void Tick()
    {
        if(!EditorApplication.isPlaying||EditorApplication.timeSinceStartup<next)return;
        try{if(!started){Prepare();cases=Cases();started=true;}if(!cases.MoveNext()){Need(!errors,"No Unity errors.");Finish(0);}}
        catch(Exception error){Debug.LogException(error);Finish(1);}
    }
    static void Prepare()
    {
        run=Object.FindFirstObjectByType<SurvivalRunController>();inventory=run.Player.GetComponent<PlayerItemInventory>();combat=run.Player.GetComponent<PlayerCombatController>();passive=run.Player.GetComponent<IsaacPassiveRuntime>();
        sword=(WeaponAttackDefinition)Field(combat,"equippedWeapon");Call("Prepare");
        manifest=AssetDatabase.LoadAssetAtPath<IsaacContentManifest>(IsaacContentAuthoring.ManifestPath);catalog=AssetDatabase.LoadAssetAtPath<ItemCatalog>(IsaacContentAuthoring.CatalogPath);
        manifest.ValidateDraft();catalog.Validate();Need(manifest.ReadyCount==50&&manifest.entries.Count==50&&catalog.Entries.Count==50,"Exactly50 permanent runtime-backed definitions.");
        Need(run.Definition.itemCatalog==null,"Saved run remains unregistered until all50 complete.");
        manifest.ValidateFinal(catalog);Need(manifest.IsComplete,"All50 references pass final structural registration guard.");
        foreach(var entry in manifest.entries)
        {
            Need(entry.description.Contains("[최대 "+entry.maximumStacks+"중첩]"),"Visible description includes stack cap "+entry.id);
            if(entry.status==IsaacContentStatus.PendingRuntime){Need(entry.item==null&&!File.Exists(IsaacContentAuthoring.Folder+"/Items/"+entry.id+".asset"),"Pending has no fake permanent item "+entry.id);continue;}
            string path=AssetDatabase.GetAssetPath(entry.item);Need(path==IsaacContentAuthoring.Folder+"/Items/"+entry.id+".asset","Actual definition stored under permanent Data path "+entry.id);
            Need(!string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path)),"Stable GUID "+entry.id);
            foreach(var dependency in AssetDatabase.GetDependencies(path,true))Need(!dependency.Contains("IsaacBatch1Candidates"),"Permanent item has no fixture asset dependency "+dependency);
            var data=new SerializedObject(entry.item);var attacks=data.FindProperty("attackModifiers");var grants=data.FindProperty("acquisitionGrants");
            if(entry.consumerFamily=="First")Need(attacks.arraySize==1&&attacks.GetArrayElementAtIndex(0).objectReferenceValue is IsaacItemAttackModifier first&&first.Kind.ToString()==entry.consumerKind,"Serialized first10 kind "+entry.id);
            else if(entry.consumerFamily=="Advanced")Need(attacks.arraySize==1&&attacks.GetArrayElementAtIndex(0).objectReferenceValue is IsaacAdvancedAttackModifier advanced&&advanced.Kind.ToString()==entry.consumerKind,"Serialized advanced kind "+entry.id);
            else if(entry.consumerFamily=="Passive")Need(grants.arraySize==1&&grants.GetArrayElementAtIndex(0).objectReferenceValue is IsaacPassiveGrantDefinition grant&&grant.Kind.ToString()==entry.consumerKind,"Serialized passive grant kind "+entry.id);
            else
            {
                Need(grants.arraySize==1&&grants.GetArrayElementAtIndex(0).objectReferenceValue is IsaacCompanionGrantDefinition companion&&companion.Kind.ToString()==entry.consumerKind,"Serialized companion grant kind "+entry.id);
                var grantData=new SerializedObject(grants.GetArrayElementAtIndex(0).objectReferenceValue);var relay=grantData.FindProperty("onKillEffect").objectReferenceValue;var effects=data.FindProperty("combatEffects");
                if(entry.consumerKind=="Infestation2")Need(relay is IsaacCompanionKillEffectDefinition&&effects.arraySize==1&&effects.GetArrayElementAtIndex(0).objectReferenceValue==relay,"Infestation grant and item reference the same permanent item-local relay.");
                else Need(relay==null&&effects.arraySize==0,"Other companion kinds have no stray kill relay.");
            }
            Need(FindCatalog(entry.item)!=null&&!FindCatalog(entry.item).requiresModularAttack,"Saved catalog includes ready item without unsupported sword exclusion "+entry.id);
        }
    }
    static IEnumerator Cases()
    {
        foreach(var entry in manifest.entries)if(entry.status==IsaacContentStatus.Ready)
        {
            Setup(entry);int changed=0;Action notify=()=>changed++;inventory.Changed+=notify;
            bool fullHeal=entry.consumerFamily=="First"&&(entry.consumerKind=="SacredHeart"||entry.consumerKind=="MagicMushroom");
            if(fullHeal)Hit(10);
            int beforeSources=inventory.Items.Count;Need(inventory.CanAcquire(entry.item),"Real saved item CanAcquire "+entry.id);Need(inventory.Items.Count==beforeSources&&changed==0,"CanAcquire is pure "+entry.id);
            var source=Acquire(entry.item);Need(source.Definition==entry.item&&changed==1,"One committed source/Changed for actual saved definition "+entry.id);inventory.Changed-=notify;
            if(fullHeal)Need(run.Health.Current==run.Health.Maximum&&FindReceipt(source.SourceId)?.Status==ItemGrantStatus.Delivered,"Real saved full-heal grant pays after commit "+entry.id);
            if(entry.consumerFamily=="Passive")PassiveEffect(entry,source);else if(entry.consumerFamily=="Companion")CompanionEffect(entry,source);else AttackEffect(entry);
            int max=entry.maximumStacks;for(int stack=1;stack<max;stack++)Acquire(entry.item);
            int count=inventory.Items.Count,receipts=inventory.GrantReceipts.Count;float hp=run.Health.Current;
            Need(!inventory.CanAcquire(entry.item)&&!inventory.TryAcquire(entry.item,null,out _),"Real cap rejects extra acquisition "+entry.id);
            Need(inventory.Items.Count==count&&inventory.GrantReceipts.Count==receipts&&Mathf.Approximately(hp,run.Health.Current),"Cap rejection has no payout or world mutation "+entry.id);
            foreach(var acquired in new List<ItemAcquisition>(inventory.Items))if(acquired.Definition==entry.item)Need(inventory.RemoveSource(acquired.SourceId),"Remove saved source "+entry.id);
            Need(inventory.CanAcquire(entry.item),"Final removal restores eligibility "+entry.id);
            if(entry.consumerFamily=="Passive")Need(!passive.Has(Enum.Parse<IsaacPassiveKind>(entry.consumerKind)),"Final removal unbinds actual passive "+entry.id);
            if(entry.consumerFamily=="Companion")Need(!passive.HasCompanion(Enum.Parse<IsaacCompanionKind>(entry.consumerKind)),"Final removal unbinds actual companion "+entry.id);
            records.Add(new ContentObservation{Id=entry.id,AssetPath=AssetDatabase.GetAssetPath(entry.item),Guid=AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(entry.item)),Consumer=entry.consumerFamily+":"+entry.consumerKind,Positive=true,CapRejected=true,Removed=true});
            Debug.Log("[IsaacContentChecks] PASS actual saved item "+entry.id);yield return null;
        }
        // Every authored item is also eligible with the preserved authored sword equipped.
        foreach(var entry in manifest.entries)if(entry.status==IsaacContentStatus.Ready)
        {Call("Clear");combat.EquipWeapon(sword);run.Health.Heal(float.MaxValue);Need(inventory.CanAcquire(entry.item),"Actual sword eligibility "+entry.id);var source=Acquire(entry.item);Need(inventory.RemoveSource(source.SourceId),"Actual sword lifecycle "+entry.id);}
        Call("Clear");Need(run.Definition.itemCatalog==null,"No per-item test prematurely registers saved catalog.");
    }
    static void Setup(IsaacContentEntry entry)
    {
        Call("Clear");object bounds=entry.consumerKind=="DrFetus"?(Rect?)new Rect(-1,-1,2,2):null;
        var weapon=(WeaponAttackDefinition)Call("Weapon",new object[]{bounds});combat.EquipWeapon(weapon);run.Health.Heal(float.MaxValue);ResetImmunity();
        Set(passive,"encounterDamaged",false);var probe=(IsaacAdvancedProbe)Call("AddProbe");typeof(IsaacAdvancedChecks).GetField("probe",Static).SetValue(null,probe);
    }
    static void AttackEffect(IsaacContentEntry entry)
    {
        var kind=entry.consumerKind;Vector2 point=kind=="DrFetus"?new Vector2(.8f,0):kind=="SpoonBender"||kind=="SacredHeart"?new Vector2(2,1.2f):kind=="Godhead"?new Vector2(2,.9f):new Vector2(2,0);
        Target(point);if(kind=="JacobsLadder")Target(new Vector2(3.5f,0));
        if(kind=="EpicFetus")((WeaponAttackRuntime)typeof(IsaacAdvancedChecks).GetProperty("RuntimeBase",Static).GetValue(null)).SetAimPoint((Vector2)run.Player.transform.position+point);
        Call("Shoot",1f,kind!="EpicFetus");Advance(2.1f);
        var state=State;Need(state.Attacks.Count==1&&state.Hits.Count>0,"Real saved attack produces actual damage "+entry.id);
        if(entry.consumerFamily=="Advanced")
        {
            var type=Enum.Parse<IsaacAdvancedKind>(kind);var form=(AttackBranchKind?)Call("Form",type);
            if(form.HasValue)Need(state.Emits.Exists(x=>x.BodyKind==form.Value),"Saved advanced primary form "+entry.id);
        }
        switch(kind)
        {
            case "DoubleShot":Need(state.Emits.Count==2,"Saved DoubleShot emits two.");Near(state.Hits[0].Result.ResolvedDamage,8,"Saved DoubleShot damage.");break;
            case "MutantSpider":Need(state.Emits.Count==4,"Saved MutantSpider emits four.");break;
            case "SacredHeart":Near(state.Hits[0].Result.ResolvedDamage,24,"Saved SacredHeart canonical numeric stage.");break;
            case "MagicMushroom":Near(state.Hits[0].Result.ResolvedDamage,15.45f,"Saved mushroom canonical damage.");Need(run.Health.Maximum>=24,"Saved mushroom actual maxHP modifier.");break;
            case "CricketsHead":Near(state.Hits[0].Result.ResolvedDamage,15.75f,"Saved head canonical damage.");break;
            case "Brimstone":Need(state.Hits.FindAll(x=>x.BodyKind==AttackBranchKind.Brimstone).Count==9,"Saved Brimstone nine ticks.");break;
            case "SoyMilk":Near(state.Hits[0].Result.ResolvedDamage,2,"Saved SoyMilk damage.");break;
            case "AlmondMilk":Near(state.Hits[0].Result.ResolvedDamage,3,"Saved AlmondMilk damage.");break;
            case "Godhead":Need(state.Hits.Exists(x=>x.OriginKind==CombatEventOrigin.Proc&&Mathf.Approximately(x.Result.ResolvedDamage,2)),"Saved Godhead actual aura.");break;
            case "Ipecac":Need(state.Hits.Exists(x=>x.BodyKind==AttackBranchKind.Explosion&&Mathf.Approximately(x.Result.ResolvedDamage,50)),"Saved Ipecac damage50.");break;
            case "DrFetus":Need(state.Hits.Exists(x=>x.BodyKind==AttackBranchKind.Explosion&&Mathf.Approximately(x.Result.ResolvedDamage,80)),"Saved DrFetus damage80.");break;
            case "EpicFetus":Need(state.Hits.Exists(x=>x.BodyKind==AttackBranchKind.Explosion&&Mathf.Approximately(x.Result.ResolvedDamage,200)),"Saved EpicFetus damage200.");break;
            case "JacobsLadder":Need(state.Hits.Exists(x=>x.BodyKind==AttackBranchKind.Electric),"Saved Ladder chain damage.");break;
        }
    }
    static void PassiveEffect(IsaacContentEntry entry,ItemAcquisition source)
    {
        var kind=Enum.Parse<IsaacPassiveKind>(entry.consumerKind);var state=passive.FindState(source.SourceId);
        Need(state!=null&&passive.Has(kind),"Saved grant owns real runtime state "+entry.id);
        var receipt=FindReceipt(source.SourceId);Need(receipt!=null&&receipt.Status==ItemGrantStatus.Delivered&&receipt.OwnershipActive,"Saved grant committed once "+entry.id);
        switch(kind)
        {
            case IsaacPassiveKind.HolyMantle:Need(Hit(12).Status==PlayerDamageStatus.Blocked,"Saved Mantle blocks real request.");Need(Hit(2).Damage==2,"Saved Mantle consumed once.");break;
            case IsaacPassiveKind.Wafer:Need(Hit(12).Damage==6,"Saved Wafer caps real damage.");break;
            case IsaacPassiveKind.Pyromaniac:Hit(20);float hp=run.Health.Current;Need(Hit(6,PlayerDamageTags.Explosion).Status==PlayerDamageStatus.Blocked,"Saved Pyro blocks explosion.");Near(run.Health.Current,hp+6,"Saved Pyro converts damage to heal.");break;
            case IsaacPassiveKind.HostHat:Need(Hit(6,PlayerDamageTags.Explosion).Status==PlayerDamageStatus.Blocked,"Saved HostHat immunity.");break;
            case IsaacPassiveKind.Infamy:Seed(v=>v<.5f);Need(Hit(2,PlayerDamageTags.None,PlayerDamageKind.EnemyProjectile).Status==PlayerDamageStatus.Blocked,"Saved Infamy actual chance block.");break;
            case IsaacPassiveKind.StopWatch:Near(passive.EnemyTimeFactor,.8f,"Saved StopWatch actual enemy time factor.");Near(passive.LiveProjectileTimeFactor,.8f,"Saved StopWatch actual projectile time factor.");break;
            case IsaacPassiveKind.GnawedLeaf:passive.NotifyValidChargeStart();passive.Tick(1.01f);Need(passive.IsStatue&&Hit(12).Status==PlayerDamageStatus.Blocked,"Saved Leaf statue/real immunity.");break;
            case IsaacPassiveKind.DeadCat:Need(run.Health.Maximum==12&&run.Health.Current==12&&state.RemainingLives==9,"Saved Cat capacity loss and lives.");var lethal=Hit(100);Need(lethal.Revived&&state.RemainingLives==8&&run.Health.Current==12,"Saved Cat actual lethal interception.");break;
            case IsaacPassiveKind.BloodyLust:float damage=run.Player.Stats.AttackPower;Hit(1);Near(run.Player.Stats.AttackPower,damage+.5f,"Saved BloodyLust real growth.");break;
            case IsaacPassiveKind.CrownOfLight:Need(state.ProtectionHealth==24&&passive.CrownActive,"Saved Crown one-shot shield and condition.");Target(new Vector2(2,0));Call("Shoot",1f,true);Advance(.4f);Near(State.Hits[0].Result.ResolvedDamage,20,"Saved Crown actual outgoing damage.");Hit(2);Need(state.ProtectionHealth==22&&!passive.CrownActive,"Saved Crown shield-hit disables conditional multiplier.");break;
            case IsaacPassiveKind.SteamSale:Need(passive.Price(12)==6&&passive.Price(8)==4,"Saved SteamSale actual quote consumer.");break;
            case IsaacPassiveKind.ContractFromBelow:Seed(v=>v<2f/3);Need(passive.KillRewardCopies()==2,"Saved Contract double packet roll.");Seed(v=>v>=2f/3);Need(passive.KillRewardCopies()==0,"Saved Contract actual loss branch.");break;
        }
    }
    static void CompanionEffect(IsaacContentEntry entry,ItemAcquisition source)
    {
        var kind=Enum.Parse<IsaacCompanionKind>(entry.consumerKind);var state=passive.FindCompanionState(source.SourceId);
        Need(state!=null&&passive.HasCompanion(kind)&&FindReceipt(source.SourceId)?.Status==ItemGrantStatus.Delivered,"Saved companion grant delivered and active "+entry.id);
        if(kind==IsaacCompanionKind.PsyFly)
        {
            var unit=Unit(kind);var shots=AlphaHostileShots.Instance;shots.Clear();shots.Fire(unit.Position,Vector2.right,0,1);passive.Tick(.001f);
            Need(state.Interceptions==1&&shots.ActiveCount==0,"Saved PsyFly actually intercepts hostile shot.");
        }
        else if(kind==IsaacCompanionKind.Incubus||kind==IsaacCompanionKind.TwistedPair)
        {
            var emissions=new List<CompanionEmissionObservation>();Action<CompanionEmissionObservation> capture=x=>emissions.Add(x);passive.CompanionEmitted+=capture;
            Target(kind==IsaacCompanionKind.Incubus?new Vector2(1,-.35f):new Vector2(1,.65f));Call("Shoot",1f,true);Advance(.4f);passive.CompanionEmitted-=capture;
            Need(emissions.Count==(kind==IsaacCompanionKind.Incubus?1:2)&&State.Attacks.Count==1,"Saved familiar copies exactly once per participant.");
            float expected=kind==IsaacCompanionKind.Incubus?7.5f:3.75f;
            Need(State.Hits.Exists(x=>x.OriginKind==CombatEventOrigin.Replica&&Mathf.Abs(x.Result.ResolvedDamage-expected)<.01f),"Saved familiar actual replica damage.");
        }
        else if(kind==IsaacCompanionKind.Infestation2)
        {
            Target(new Vector2(1,0),1);Call("Shoot",1f,true);Advance(.2f);
            Need(state.SpawnedSpiders==1&&passive.ActiveSpiders==1,"Saved same-asset relay creates real spider from actual primary kill.");Near(Unit(kind).Damage,30,"Saved spider captures3D.");
        }
        else if(kind==IsaacCompanionKind.Succubus)
        {
            var unit=Unit(kind);var target=Target(unit.Position-(Vector2)run.Player.transform.position);float hp=target.CurrentHealth;passive.Tick(.001f);
            Near(hp-target.CurrentHealth,2.5f,"Saved Succubus real aura damage.");Near(passive.CompanionOwnerDamageMultiplier,1.5f,"Saved Succubus actual owner multiplier.");
        }
        else
        {
            Acquire(Saved("isaac-psy-fly"));var unit=Unit(IsaacCompanionKind.PsyFly);var target=Target(unit.Position-(Vector2)run.Player.transform.position);float hp=target.CurrentHealth;
            passive.Tick(.0001f);Near(hp-target.CurrentHealth,2,"Saved enhancement changes actual PsyFly contact damage.");Near(Unit(IsaacCompanionKind.PsyFly).VisualScale,1.25f,"Saved enhancement changes actual visual scale.");
        }
    }
    static CompanionUnitSnapshot Unit(IsaacCompanionKind kind){foreach(var unit in passive.CaptureCompanions())if(unit.Kind==kind)return unit;throw new Exception("Missing unit "+kind);}
    static ItemDefinition Saved(string id){foreach(var entry in manifest.entries)if(entry.id==id)return entry.item;throw new Exception(id);}
    static void Seed(Func<float,bool> wanted){for(int i=0;i<10000;i++){UnityEngine.Random.InitState(i);if(wanted(UnityEngine.Random.value)){UnityEngine.Random.InitState(i);return;}}throw new Exception("Seed not found.");}
    static ItemGrantReceipt FindReceipt(string id){foreach(var receipt in inventory.GrantReceipts)if(receipt.SourceId==id)return receipt;return null;}
    static ItemCatalogEntry FindCatalog(ItemDefinition item){foreach(var entry in catalog.Entries)if(entry.item==item)return entry;return null;}
    static void ResetImmunity()=>Set(run.Health,"immuneUntil",0f);
    static PlayerDamageResult Hit(float amount,PlayerDamageTags tags=PlayerDamageTags.None,PlayerDamageKind kind=PlayerDamageKind.General){ResetImmunity();return run.Health.TakeDamage(new PlayerDamageContext(amount,kind,tags:tags,explosionId:tags==PlayerDamageTags.Explosion?Guid.NewGuid().ToString():null));}
    static EnemyActor Target(Vector2 point,float health=100000)=>(EnemyActor)Call("Target",point,health,.4f);
    static void Advance(float seconds)=>Call("Advance",seconds);
    static ItemAcquisition Acquire(ItemDefinition item)=>(ItemAcquisition)Call("Acquire",item);
    static IsaacAdvancedProbe.State State=>(IsaacAdvancedProbe.State)typeof(IsaacAdvancedChecks).GetProperty("State",Static).GetValue(null);
    static object Call(string method,params object[] args)=>typeof(IsaacAdvancedChecks).GetMethod(method,Static).Invoke(null,args);
    static object Field(object owner,string name){for(var type=owner.GetType();type!=null;type=type.BaseType){var field=type.GetField(name,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public);if(field!=null)return field.GetValue(owner);}throw new MissingFieldException(name);}
    static void Set(object owner,string name,object value)=>IsaacContentAuthoring.Set(owner,name,value);
    static void Need(bool condition,string message){assertions++;if(!condition)throw new InvalidOperationException(message);}
    static void Near(float actual,float expected,string message)=>Need(Mathf.Abs(actual-expected)<.01f,message+" ("+actual+"/"+expected+")");
    static void Finish(int code)
    {EditorApplication.update-=Tick;Application.logMessageReceived-=OnLog;Call("Clear");Directory.CreateDirectory("Logs");File.WriteAllText("Logs/IsaacContent-observations.json",JsonUtility.ToJson(new ContentObservations{ExitCode=code,Assertions=assertions,Items=records.ToArray()},true));Debug.Log("[IsaacContentChecks] "+assertions+" assertions; "+records.Count+"/50 permanent definitions; exit "+code);BatchCheckGuard.Finish(Key,code);}
}
[Serializable]public sealed class ContentObservation{public string Id,AssetPath,Guid,Consumer;public bool Positive,CapRejected,Removed;}
[Serializable]public sealed class ContentObservations{public int ExitCode,Assertions;public ContentObservation[] Items;}
