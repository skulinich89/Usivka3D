using System;

namespace Sloboda.Core
{
    public enum Menu { Chest, Cooking, Granary }

    /// <summary>Everything the model tells the outside world.</summary>
    public sealed class GameEvents
    {
        public Action<string> Notify = delegate { };
        public Action InventoryChanged = delegate { };
        /// <summary>Quest progress key (an item id or an action such as "cow_milked").</summary>
        public Action<string> Progress = delegate { };
        public Action QuestsChanged = delegate { };
        public Action<Quest> QuestTurnedIn = delegate { };
        public Action<Season> SeasonChanged = delegate { };
        public Action<CaughtFish> FishCaught = delegate { };
        public Action<Interactable> Spawned = delegate { };
        public Action<Villager> Talked = delegate { };
        public Action<MarketStall> TradeOpened = delegate { };
        public Action<Menu> MenuOpened = delegate { };
        public Action<string> Sound = delegate { };
        public Action PlayerHurt = delegate { };
        public Action PlayerDied = delegate { };
        public Action Slept = delegate { };
        public Action FishingStarted = delegate { };
    }
}
