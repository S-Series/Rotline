using System;
using System.Collections.Generic;
using UnityEngine;

public enum IsaacContentStatus { PendingRuntime, Ready }
[Serializable]
public sealed class IsaacContentEntry
{
    public string id,originalEnglishName,displayName;
    [TextArea]public string description,originalEffectSummary,adaptation,downside,stackPolicy;
    public string sourceUrl,verificationFamily,consumerFamily,consumerKind,verificationEvidence;
    public int maximumStacks;
    public IsaacContentStatus status;
    public ItemDefinition item;
}

// Permanent authored metadata. Pending runtime entries never become usable placeholder items.
[CreateAssetMenu(menuName="Game/Items/Isaac/Content Manifest")]
public sealed class IsaacContentManifest:ScriptableObject
{
    public int version=1;
    public List<IsaacContentEntry> entries=new();
    public int ReadyCount{get{int count=0;foreach(var entry in entries)if(entry.status==IsaacContentStatus.Ready&&entry.item!=null)count++;return count;}}
    public bool IsComplete=>entries.Count==50&&ReadyCount==50;
    public void ValidateDraft()
    {
        if(entries.Count!=50)throw new ArgumentException("Manifest must preserve exactly50 selected IDs.");
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var entry in entries)
        {
            if(entry==null||string.IsNullOrWhiteSpace(entry.id)||!ids.Add(entry.id))throw new ArgumentException("Duplicate or missing selected ID.");
            foreach(var text in new[]{entry.originalEnglishName,entry.displayName,entry.description,entry.originalEffectSummary,entry.adaptation,entry.downside,entry.stackPolicy,entry.verificationFamily,entry.consumerFamily,entry.consumerKind,entry.verificationEvidence})
                if(string.IsNullOrWhiteSpace(text)||text.Contains('\ufffd'))throw new ArgumentException("Missing or unreadable metadata: "+entry.id);
            if(!Uri.TryCreate(entry.sourceUrl,UriKind.Absolute,out var url)||(url.Scheme!="https"&&url.Scheme!="http"))throw new ArgumentException("Invalid source URL: "+entry.id);
            if(entry.maximumStacks<1)throw new ArgumentException("Finite declared stack limit required: "+entry.id);
            if(entry.status==IsaacContentStatus.Ready)
            {
                if(entry.item==null||entry.item.Id!=entry.id||entry.item.DisplayName!=entry.displayName||entry.item.Description!=entry.description||entry.item.MaximumStacks!=entry.maximumStacks||entry.item.Icon!=null)
                    throw new ArgumentException("Ready metadata and permanent item disagree: "+entry.id);
            }
            else if(entry.item!=null)throw new ArgumentException("Pending runtime cannot reference a completed placeholder item: "+entry.id);
        }
    }
    public void ValidateFinal(ItemCatalog catalog)
    {
        ValidateDraft();if(!IsComplete)throw new InvalidOperationException("Final registration requires all50 actual runtime-backed item assets.");
        if(catalog==null||catalog.Entries.Count!=50)throw new ArgumentException("Final catalog must contain exactly50 entries.");catalog.Validate();
        var items=new HashSet<ItemDefinition>();foreach(var entry in entries)items.Add(entry.item);
        foreach(var entry in catalog.Entries)if(!items.Remove(entry.item))throw new ArgumentException("Final catalog has an alias or unexpected item.");
        if(items.Count!=0)throw new ArgumentException("Final catalog omitted selected items.");
    }
}
