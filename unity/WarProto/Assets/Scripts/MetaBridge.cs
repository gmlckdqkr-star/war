using System;
using UnityEngine;
using GG.Meta;

/// <summary>
/// Unity side of the meta layer (save, campaign, threats, store). Lazy: nothing happens until the game first asks,
/// so the battle prototype runs exactly as before. Saves at checkpoints and when the app loses focus
/// (Android may kill a backgrounded app without calling quit).
/// </summary>
public static class MetaBridge
{
    static SaveStore store;
    static Campaign campaign;
    static Entitlements entitlements;

    public static Campaign Campaign { get { Boot(); return campaign; } }
    public static Entitlements Entitlements { get { Boot(); return entitlements; } }
    public static LoadSource LoadedFrom { get { Boot(); return store.LastLoad; } }

    /// <summary>Plug the real store adapter in here once a Play Console account exists; until then the stub.</summary>
    public static Func<IStore> StoreFactory = () => new StubStore();

    static void Boot()
    {
        if (campaign != null) return;
        store = new SaveStore(System.IO.Path.Combine(Application.persistentDataPath, "gg"));
        var data = store.Load();
        if (store.LastLoad != LoadSource.Main && store.LastLoad != LoadSource.NewGame)
            Debug.LogWarning("[GG] save loaded from " + store.LastLoad + " " + store.LastError);
        campaign = new Campaign(data);
        entitlements = new Entitlements(data, StoreFactory(), Checkpoint);
        entitlements.Start();
        Application.focusChanged += focused => { if (!focused) Checkpoint(); };
        Application.quitting += Checkpoint;
    }

    /// <summary>Call after a battle ends, a threat is answered, or anything the player would hate to lose.</summary>
    public static void Checkpoint()
    {
        if (campaign == null) return;
        if (!store.Save(campaign.Data)) Debug.LogWarning("[GG] save failed: " + store.LastError);
    }
}
