using KSP.Localization;
using UnityEngine;

namespace SimpleSampleScience
{
    /// <summary>
    /// Stock click-a-part targeting for samples, built exactly like ExperimentTransfer.
    /// PartItemTransfer.Setup only looks at the source part's vessel, highlights valid parts in the destination colour
    /// and semi-valid parts in the source colour, locks controls, and dismisses itself (Interrupted) on vessel modified,
    /// situation change or vessel switch. Escape cancels.
    ///
    /// Used for the drill (sourceTank = null) and for tank-to-tank moves. A valid target is an ore tank with no sample,
    /// not mid-transfer, and at least `size` units of free space.
    /// </summary>
    public class SampleTransfer : PartItemTransfer
    {
        private ModuleSampleTank sourceTank;
        private double size;

        public static SampleTransfer Create(Part src, ModuleSampleTank sourceTank, double size,
                                            Callback<DismissAction, Part> onDismiss)
        {
            // Stock callers guard this before Create. If Setup finds another transfer running it dismisses the new
            // one before partSelectors exists, and the base OnDestroy then throws on the null list.
            if (Instance != null)
            {
                ScreenMessages.PostScreenMessage(Localizer.Format("#SSS_Transfer_Busy"), 3f, ScreenMessageStyle.UPPER_CENTER);
                return null;
            }

            SampleTransfer t = new GameObject("SSS Sample Transfer").AddComponent<SampleTransfer>();

            // Set these BEFORE Setup: Setup calls IsValidPart for every part straight away.
            t.sourceTank = sourceTank;
            t.size = size;

            // itemType is localized by Setup; itemName goes into stock's instruction string as-is, so localize it here.
            t.Setup(src, "#SSS_Transfer_ItemType", Localizer.Format("#SSS_Transfer_ItemName"), "#SSS_Transfer_SemiValid", onDismiss);
            return t;
        }

        private static ModuleSampleTank Tank(Part p) => p.FindModuleImplementing<ModuleSampleTank>();

        protected override bool IsValidPart(Part p)
        {
            ModuleSampleTank m = Tank(p);
            return m != null && m != sourceTank && m.CanAccept(size, out _);
        }

        // Every other ore tank lights up in the source colour, and clicking it explains why it can't be used.
        protected override bool IsSemiValidPart(Part p)
        {
            ModuleSampleTank m = Tank(p);
            return m != null && m != sourceTank;
        }

        /// <summary>
        /// Setup sorts valid from semi-valid only once, when the transfer opens. A tank that became valid since then
        /// is re-checked on click and accepted.
        /// </summary>
        protected override void OnSemiValidPartSelect(Part p)
        {
            ModuleSampleTank m = Tank(p);
            string key = null;
            if (m != null && m.CanAccept(size, out key))
            {
                OnPartSelect(p);
                return;
            }
            ScreenMessages.PostScreenMessage(Localizer.Format(key ?? semiValidMessage, size.ToString("0")), scMsgWarning);
        }

        // Warn only. Dismissing from here runs before partSelectors exists (same OnDestroy crash as above).
        protected override void AfterPartsFound()
        {
            if (validParts.Count == 0)
                ScreenMessages.PostScreenMessage(Localizer.Format("#SSS_Transfer_NoTanks"), scMsgWarning);
        }
    }
}
