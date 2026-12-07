using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

// Explicit asset authoring only. Never rebuilds scenes, prefabs or reward arrays.
public static class IsaacContentAuthoring
{
    public const string Folder="Assets/Data/Isaac",ManifestPath=Folder+"/Isaac50Manifest.asset",CatalogPath=Folder+"/IsaacCatalog.asset";
    [Serializable]public sealed class Input{public int version;public InputEntry[] entries;}
    [Serializable]public sealed class InputEntry
    {public string id,originalEnglishName,displayName,description,originalEffectSummary,sourceUrl,adaptation,downside,stackPolicy,verificationFamily,consumerFamily,consumerKind,status,verificationEvidence;public int maximumStacks;}
    public static void RunBatch()
    {
        try{Author();Debug.Log("[IsaacContentAuthoring] PASS50 permanent items and metadata rows; run registration remains a separate explicit step.");EditorApplication.Exit(0);}
        catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}
    }
    public static void Author()
    {
        if(!Application.isBatchMode||EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Use isolated batch Editor outside Play.");
        var input=JsonUtility.FromJson<Input>(File.ReadAllText(Folder+"/authoring-input.json"));
        if(input.entries==null||input.entries.Length!=50)throw new ArgumentException("Expected all50 selected metadata rows.");
        foreach(var suffix in new[]{"Items","Modules","Grants","Visuals"})Directory.CreateDirectory(Folder+"/"+suffix);AssetDatabase.Refresh();
        var wave=Copy<ProjectileShapeDefinition>("Assets/IsaacBatch1Candidates/WaveShape.asset","Modules/WaveShape.asset");
        var scythe=Copy<ScytheShapeDefinition>("Assets/IsaacBatch1Candidates/ScytheShape.asset","Modules/ScytheShape.asset");
        var linear=Copy<LinearTrajectoryDefinition>("Assets/IsaacBatch1Candidates/Linear.asset","Modules/Linear.asset");
        var homing=Copy<HomingTrajectoryDefinition>("Assets/IsaacBatch1Candidates/Homing.asset","Modules/Homing.asset");
        var beam=Copy<BeamShapeDefinition>("Assets/Data/CombatExamples/Shape_Beam.asset","Modules/Beam.asset");
        var ring=Copy<RingShapeDefinition>("Assets/Data/CombatExamples/Shape_Ring.asset","Modules/Ring.asset");
        var material=Copy<Material>("Assets/IsaacBatch1Candidates/Wave.mat","Visuals/Wave.mat");
        string prefabPath=Folder+"/Visuals/Wave.prefab";var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if(prefab==null)
        {
            if(!AssetDatabase.CopyAsset("Assets/IsaacBatch1Candidates/Wave.prefab",prefabPath))throw new IOException("Cannot copy authored wave prefab.");
            var contents=PrefabUtility.LoadPrefabContents(prefabPath);
            try{contents.GetComponent<LineRenderer>().sharedMaterial=material;PrefabUtility.SaveAsPrefabAsset(contents,prefabPath);}finally{PrefabUtility.UnloadPrefabContents(contents);}
            prefab=AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        }
        var heal=Ensure<FullHealAcquisitionGrant>("Grants/FullHeal.asset");
        var manifest=Ensure<IsaacContentManifest>("Isaac50Manifest.asset");var catalog=Ensure<ItemCatalog>("IsaacCatalog.asset");
        var metadata=new List<IsaacContentEntry>();var ready=new List<ItemCatalogEntry>();
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var row in input.entries)
        {
            if(!ids.Add(row.id))throw new ArgumentException("Duplicate source ID: "+row.id);
            var entry=new IsaacContentEntry{id=row.id,originalEnglishName=row.originalEnglishName,displayName=row.displayName,description=row.description,originalEffectSummary=row.originalEffectSummary,sourceUrl=row.sourceUrl,adaptation=row.adaptation,downside=row.downside,stackPolicy=row.stackPolicy,verificationFamily=row.verificationFamily,maximumStacks=row.maximumStacks,consumerFamily=row.consumerFamily,consumerKind=row.consumerKind,verificationEvidence=row.verificationEvidence,status=row.status=="Ready"?IsaacContentStatus.Ready:IsaacContentStatus.PendingRuntime};
            if(entry.status==IsaacContentStatus.PendingRuntime){metadata.Add(entry);continue;}
            var item=Ensure<ItemDefinition>("Items/"+row.id+".asset");item.name=row.originalEnglishName;
            Set(item,"id",row.id);Set(item,"displayName",row.displayName);Set(item,"description",row.description);Set(item,"maximumStacks",row.maximumStacks);
            var stats=new List<ItemStatModifier>();var grants=new List<ItemAcquisitionGrantDefinition>();var attacks=new List<AttackRecipeModifier>();var effects=new List<CombatEffectDefinition>();
            if(row.consumerFamily=="First")
            {
                var mod=Ensure<IsaacItemAttackModifier>("Modules/"+row.id+".asset");Set(mod,"id","isaac-contribution-"+row.consumerKind);Set(mod,"kind",Enum.Parse<IsaacBatch1Kind>(row.consumerKind));Set(mod,"maximumStacks",row.maximumStacks);
                Set(mod,"waveShape",wave);Set(mod,"scytheShape",scythe);Set(mod,"linearTrajectory",linear);Set(mod,"homingTrajectory",homing);Set(mod,"wavePrefab",prefab);EditorUtility.SetDirty(mod);attacks.Add(mod);
                if(row.consumerKind=="SacredHeart"||row.consumerKind=="MagicMushroom")
                {stats.Add(new ItemStatModifier{stat=StatKey.MaxHealth,type=ModifierType.BaseFlat,amount=12});grants.Add(heal);}
                if(row.consumerKind=="MagicMushroom")
                {stats.Add(new ItemStatModifier{stat=StatKey.MoveSpeed,type=ModifierType.BaseFlat,amount=.3f});stats.Add(new ItemStatModifier{stat=StatKey.AttackRange,type=ModifierType.BaseFlat,amount=2.5f});}
            }
            else if(row.consumerFamily=="Advanced")
            {
                var mod=Ensure<IsaacAdvancedAttackModifier>("Modules/"+row.id+".asset");Set(mod,"id","advanced-"+row.consumerKind);Set(mod,"kind",Enum.Parse<IsaacAdvancedKind>(row.consumerKind));Set(mod,"maximumStacks",row.maximumStacks);
                Set(mod,"projectile",wave);Set(mod,"beam",beam);Set(mod,"ring",ring);Set(mod,"homing",homing);Set(mod,"linear",linear);Set(mod,"visualPrefab",prefab);Set(mod,"patternSeed",12345);EditorUtility.SetDirty(mod);attacks.Add(mod);
            }
            else if(row.consumerFamily=="Passive")
            {
                var grant=Ensure<IsaacPassiveGrantDefinition>("Grants/"+row.id+".asset");Set(grant,"kind",Enum.Parse<IsaacPassiveKind>(row.consumerKind));EditorUtility.SetDirty(grant);grants.Add(grant);
            }
            else if(row.consumerFamily=="Companion")
            {
                var grant=Ensure<IsaacCompanionGrantDefinition>("Grants/"+row.id+".asset");Set(grant,"kind",Enum.Parse<IsaacCompanionKind>(row.consumerKind));
                IsaacCompanionKillEffectDefinition relay=null;
                if(row.consumerKind=="Infestation2"){relay=Ensure<IsaacCompanionKillEffectDefinition>("Modules/"+row.id+"-kill-relay.asset");effects.Add(relay);}
                Set(grant,"onKillEffect",relay);EditorUtility.SetDirty(grant);grants.Add(grant);
            }
            else throw new ArgumentException("Ready entry has no actual consumer: "+row.id);
            Set(item,"modifiers",stats.ToArray());Set(item,"attackModifiers",attacks.ToArray());Set(item,"acquisitionGrants",grants.ToArray());Set(item,"combatEffects",effects.ToArray());Set(item,"attackEffects",Array.Empty<AttackEffectDefinition>());EditorUtility.SetDirty(item);
            entry.item=item;metadata.Add(entry);
            ready.Add(new ItemCatalogEntry{item=item,rewardPools=ItemRewardPool.Treasure,requiresModularAttack=false,originalEnglishName=row.originalEnglishName,sourceUrl=row.sourceUrl,originalEffect=row.originalEffectSummary,adaptation=row.adaptation+" 단점: "+row.downside+" 중첩: "+row.stackPolicy,verificationFamily=row.verificationFamily});
        }
        manifest.version=input.version;manifest.entries=metadata;EditorUtility.SetDirty(manifest);Set(catalog,"entries",ready.ToArray());EditorUtility.SetDirty(catalog);
        manifest.ValidateDraft();catalog.Validate();if(manifest.ReadyCount!=50||catalog.Entries.Count!=50)throw new InvalidOperationException("Current schema expects50 actual definitions.");
        AssetDatabase.SaveAssets();
    }
    public static void RegisterFinalCatalog()
    {
        var manifest=AssetDatabase.LoadAssetAtPath<IsaacContentManifest>(ManifestPath);var catalog=AssetDatabase.LoadAssetAtPath<ItemCatalog>(CatalogPath);
        manifest.ValidateFinal(catalog); // Rejects this43-ready stage before touching the run asset.
        var run=AssetDatabase.LoadAssetAtPath<SurvivalRunDefinition>("Assets/Data/Runs/SurvivalRun.asset");run.itemCatalog=catalog;run.ValidateItemCatalog();EditorUtility.SetDirty(run);AssetDatabase.SaveAssets();
    }
    public static void RegisterBatch()
    {try{RegisterFinalCatalog();Debug.Log("[IsaacContentAuthoring] Registered verified complete50 catalog in isolated candidate only.");EditorApplication.Exit(0);}catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}}
    public static void AuditBatch()
    {
        try
        {
            var manifest=AssetDatabase.LoadAssetAtPath<IsaacContentManifest>(ManifestPath);var catalog=AssetDatabase.LoadAssetAtPath<ItemCatalog>(CatalogPath);manifest.ValidateFinal(catalog);
            var run=AssetDatabase.LoadAssetAtPath<SurvivalRunDefinition>("Assets/Data/Runs/SurvivalRun.asset");if(run.itemCatalog!=catalog)throw new InvalidOperationException("Saved run catalog mismatch.");run.ValidateItemCatalog();
            var input=JsonUtility.FromJson<Input>(File.ReadAllText(Folder+"/authoring-input.json"));if(input.entries.Length!=manifest.entries.Count)throw new Exception("Metadata source count mismatch.");
            for(int i=0;i<input.entries.Length;i++)if(input.entries[i].id!=manifest.entries[i].id||input.entries[i].description!=manifest.entries[i].description)throw new Exception("Saved metadata order/text mismatch.");
            Debug.Log("[IsaacContentAuthoring] PASS final50 saved metadata/catalog audit; no writes.");EditorApplication.Exit(0);
        }catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}
    }
    static T Ensure<T>(string relative)where T:ScriptableObject
    {string path=Folder+"/"+relative;var asset=AssetDatabase.LoadAssetAtPath<T>(path);if(asset!=null)return asset;if(File.Exists(path))throw new IOException("Unexpected asset type: "+path);asset=ScriptableObject.CreateInstance<T>();AssetDatabase.CreateAsset(asset,path);return asset;}
    static T Copy<T>(string source,string relative)where T:Object
    {string path=Folder+"/"+relative;var asset=AssetDatabase.LoadAssetAtPath<T>(path);if(asset!=null)return asset;if(!AssetDatabase.CopyAsset(source,path))throw new IOException("Cannot copy "+source);return AssetDatabase.LoadAssetAtPath<T>(path)??throw new IOException("Cannot load "+path);}
    public static void Set(object owner,string field,object value)
    {for(var type=owner.GetType();type!=null;type=type.BaseType){var found=type.GetField(field,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);if(found!=null){found.SetValue(owner,value);return;}}throw new MissingFieldException(field);}
}
