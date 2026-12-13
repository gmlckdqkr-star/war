using System;
using System.Collections.Generic;

namespace GG.Meta
{
    /// <summary>
    /// Monetisation rules: chapters 1..<see cref="FreeChapters"/> free, one-time unlock for the rest, cosmetics.
    /// No ads, no consumables, no timers, no random rewards. Every product is non-consumable, so the store's
    /// own "restore purchases" gives it back on a new phone without any server of ours.
    /// </summary>
    public static class Catalog
    {
        public const int FreeChapters = 2;
        public const string FullCampaign = "gg.full_campaign";
        public const string BannerPack = "gg.cosmetic_banners";
        public const string CastleSkin = "gg.cosmetic_castle_sandstone";
        public const string CompleteEdition = "gg.complete_edition";

        public static readonly ProductDef[] Products =
        {
            new ProductDef(FullCampaign, "전체 연대기 해금", "3장부터 마지막 장까지 모든 전투", false),
            new ProductDef(BannerPack, "가문 깃발 모음", "깃발 문양 8종 (능력치 변화 없음)", true),
            new ProductDef(CastleSkin, "성 외관: 붉은 사암", "성벽과 탑 외관 (능력치 변화 없음)", true),
            new ProductDef(CompleteEdition, "완전판", "전체 연대기 + 모든 꾸미기", false),
        };

        /// <summary>What owning a product grants (a bundle grants its parts).</summary>
        public static string[] Grants(string id)
        {
            if (id == CompleteEdition) return new[] { CompleteEdition, FullCampaign, BannerPack, CastleSkin };
            return Find(id) != null ? new[] { id } : new string[0];
        }

        public static ProductDef Find(string id) { return Array.Find(Products, p => p.Id == id); }
    }

    public class ProductDef
    {
        public readonly string Id, Title, Description;
        public readonly bool Cosmetic;    // cosmetic products must never change gameplay
        public ProductDef(string id, string title, string desc, bool cosmetic) { Id = id; Title = title; Description = desc; Cosmetic = cosmetic; }
    }

    public enum PurchaseResult { Success, AlreadyOwned, Cancelled, Failed, Pending, NotReady, UnknownProduct }

    /// <summary>
    /// The platform store. Real builds plug in Google Play Billing / App Store (e.g. through Unity IAP) behind this;
    /// tests and the editor use <see cref="StubStore"/>.
    /// </summary>
    public interface IStore
    {
        bool Ready { get; }
        void Initialize(IList<ProductDef> products, Action<bool> done);
        void Purchase(string productId, Action<PurchaseResult> done);
        /// <summary>Ids the store says this account owns. ok=false means the store could not be asked (offline etc.).</summary>
        void Restore(Action<bool, IList<string>> done);
        /// <summary>Raised when the store delivers a purchase on its own (e.g. one that finished while the app was closed).</summary>
        event Action<string> Delivered;
    }

    /// <summary>
    /// Owned products and the buy/restore flow. Choices made for a no-support, no-server game:
    /// entitlements are only ever added, never removed (a flaky or offline store can't lock a paying player out);
    /// a purchase in flight is written to the save first, so a crash mid-purchase is settled at the next start.
    /// </summary>
    public class Entitlements
    {
        readonly SaveData data;
        readonly IStore store;
        readonly Action persist;

        public Entitlements(SaveData data, IStore store, Action persist)
        {
            this.data = data; this.store = store; this.persist = persist ?? (() => { });
            store.Delivered += id => Grant(id);
        }

        public bool Owns(string id) { return data.Owned.Contains(id); }
        public bool CanPlayChapter(int chapter) { return chapter <= Catalog.FreeChapters || Owns(Catalog.FullCampaign); }

        /// <summary>Call at start: connect, then quietly settle anything owned or in flight.</summary>
        public void Start(Action done = null)
        {
            store.Initialize(Catalog.Products, ok =>
            {
                if (!ok) { if (done != null) done(); return; }
                Restore(_ => { if (done != null) done(); });
            });
        }

        public void Buy(string id, Action<PurchaseResult> done)
        {
            if (Catalog.Find(id) == null) { done(PurchaseResult.UnknownProduct); return; }
            if (Owns(id)) { done(PurchaseResult.AlreadyOwned); return; }
            if (!store.Ready) { done(PurchaseResult.NotReady); return; }
            data.PendingPurchase = id; persist();
            store.Purchase(id, r =>
            {
                if (r == PurchaseResult.Success || r == PurchaseResult.AlreadyOwned) { Grant(id); r = PurchaseResult.Success; }
                else if (r != PurchaseResult.Pending) { data.PendingPurchase = ""; persist(); }
                done(r);
            });
        }

        public void Restore(Action<int> done)
        {
            store.Restore((ok, ids) =>
            {
                int added = 0;
                if (ok)
                {
                    foreach (var id in ids) added += Grant(id);
                    if (data.PendingPurchase != "" && !ids.Contains(data.PendingPurchase)) { data.PendingPurchase = ""; persist(); }
                }
                done(added);
            });
        }

        int Grant(string id)
        {
            int added = 0;
            foreach (var g in Catalog.Grants(id)) if (data.Owned.Add(g)) added++;
            bool cleared = data.PendingPurchase == id;
            if (cleared) data.PendingPurchase = "";
            if (added > 0 || cleared) persist();
            return added;
        }
    }

    /// <summary>In-memory store for the editor and tests. Script its answers with the public fields.</summary>
    public class StubStore : IStore
    {
        public bool InitOk = true, Online = true;
        public PurchaseResult NextResult = PurchaseResult.Success;
        public readonly HashSet<string> Account = new HashSet<string>();   // what the "store account" owns
        public int PurchaseCalls;
        public bool Ready { get; private set; }
        public event Action<string> Delivered;

        public void Initialize(IList<ProductDef> products, Action<bool> done) { Ready = InitOk && Online; done(Ready); }

        public void Purchase(string id, Action<PurchaseResult> done)
        {
            PurchaseCalls++;
            if (!Online) { done(PurchaseResult.Failed); return; }
            if (Account.Contains(id)) { done(PurchaseResult.AlreadyOwned); return; }
            var r = NextResult;
            if (r == PurchaseResult.Success) Account.Add(id);
            done(r);
        }

        public void Restore(Action<bool, IList<string>> done)
        {
            if (!Online) { done(false, new List<string>()); return; }
            done(true, new List<string>(Account));
        }

        /// <summary>Simulates the store finishing a deferred purchase (e.g. parent approval) later.</summary>
        public void CompleteDeferred(string id) { Account.Add(id); if (Delivered != null) Delivered(id); }
    }
}
