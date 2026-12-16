using System;
using KSP.Localization;
using UnityEngine;

namespace SimpleSampleScience
{
    /// <summary>
    /// Ore-tank module. A sample is a label that claims sampleAmount units of this tank's Ore, plus the ScienceData
    /// that goes with it. Nothing about the ore itself changes: moving the sample moves that much ore with the label,
    /// and the label is lost if the tank's ore drops below the claim.
    ///
    /// The tank is sealed with the stock flow padlock while it holds a sample, so converters and drills leave it alone.
    /// Opening the padlock is allowed; drawing the tank below the claim then destroys the sample.
    /// </summary>
    public class ModuleSampleTank : PartModule
    {
        public const string OreName = "Ore";

        // ---- config ----
        [KSPField] public double sampleSize = 75.0;
        [KSPField] public double pumpSeconds = 20.0;   // stock pump: a full receiving tank in 20 s

        // ---- persistent sample state ----
        [KSPField(isPersistant = true)] public string sampleLabel = string.Empty;   // "Ike, Midlands" / "Asteroid ABC-123"
        [KSPField(isPersistant = true)] public double sampleAmount;
        [KSPField(isPersistant = true)] public bool restoreFlowOnClear;            // tank was flowing before we sealed it
        [KSPField(isPersistant = true)] public bool studying;                      // a lab's ModuleSampleStudy is using it

        // ---- persistent transfer state (source side only) ----
        [KSPField(isPersistant = true)] public uint transitTargetId;               // Part.persistentId of the receiving tank
        [KSPField(isPersistant = true)] public double transitMoved;

        [KSPField(guiActive = false, guiName = "#SSS_Tank_Field")]
        public string sampleStatus = string.Empty;

        private ModuleSampleTank transitTarget;   // set on the source while pumping
        private bool receiving;                   // set on the target while it's being filled

        // Held privately, not through IScienceDataContainer, so stock "Collect All", EVA "Take Data" and science
        // boxes can never separate the data from the ore.
        private ScienceData sampleData;

        // While studying, the label stays until the study ends, even after the ore reaches 0.
        public bool HasSample => !string.IsNullOrEmpty(sampleLabel) && (sampleAmount > 0.0 || studying);
        public bool Busy => transitTarget != null || receiving || transitTargetId != 0 || studying;
        public ScienceData SampleData => sampleData;
        public string Label => sampleLabel;
        private PartResource Ore => part.Resources[OreName];
        public PartResource OreResource => Ore;

        // =====================================================================================
        // Lifecycle
        // =====================================================================================

        public override void OnLoad(ConfigNode node)
        {
            ConfigNode dataNode = node.GetNode("ScienceData");
            sampleData = dataNode != null ? new ScienceData(dataNode) : null;
        }

        public override void OnSave(ConfigNode node)
        {
            if (sampleData != null) sampleData.Save(node.AddNode("ScienceData"));
        }

        public override void OnStart(StartState state)
        {
            if (!HighLogic.LoadedSceneIsFlight) return;
            GameEvents.onPartResourceFlowStateChange.Add(OnFlowStateChange);
            if (transitTargetId != 0) ResumeTransitAfterLoad();
            RefreshUI();
        }

        public void OnDestroy()
        {
            GameEvents.onPartResourceFlowStateChange.Remove(OnFlowStateChange);
        }

        public void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight) return;

            if (transitTarget != null)
            {
                StepTransit(TimeWarp.fixedDeltaTime);
                return;
            }

            // Backstop: anything that pulled the tank below the claim (unlocked ISRU, manual pump, dump) eats the sample.
            // Skipped while a lab is studying it: the lab lowers ore and sampleAmount together.
            if (HasSample && !receiving && !studying)
            {
                PartResource ore = Ore;
                if (ore == null || ore.amount < sampleAmount - 1e-6) LoseSample();
            }
        }

        // =====================================================================================
        // Sample state
        // =====================================================================================

        /// <summary>No sample, not mid-transfer, and `size` units of free space. reasonKey takes the size as <<1>>.</summary>
        public bool CanAccept(double size, out string reasonKey)
        {
            reasonKey = null;
            PartResource ore = Ore;
            if (ore == null) { reasonKey = "#SSS_Why_NoOreTank"; return false; }
            if (HasSample) { reasonKey = "#SSS_Why_HasSample"; return false; }
            if (Busy) { reasonKey = "#SSS_Why_Busy"; return false; }
            if (ore.maxAmount - ore.amount < size - 1e-6) { reasonKey = "#SSS_Why_NoSpace"; return false; }
            return true;
        }

        /// <summary>Called by whoever is filling this tank with a sample (a drill, or a source tank). Seals it.</summary>
        public void BeginReceiving()
        {
            receiving = true;
            Seal();
            RefreshUI();
        }

        /// <summary>unseal = true when the fill was abandoned; false when SetSample follows and keeps the seal.</summary>
        public void EndReceiving(bool unseal)
        {
            receiving = false;
            if (unseal) Unseal();
            RefreshUI();
        }

        /// <summary>data may be null (sandbox, or a missing experiment definition): the label still works, with no science.</summary>
        public void SetSample(string label, double amount, ScienceData data)
        {
            sampleLabel = label;
            sampleAmount = amount;
            sampleData = data;
            if (sampleData != null) sampleData.container = part.flightID;
            Seal();
            RefreshUI();
        }

        public void ClearSample()
        {
            sampleLabel = string.Empty;
            sampleAmount = 0.0;
            sampleData = null;
            studying = false;
            Unseal();   // after the fields clear, so OnFlowStateChange doesn't warn
            RefreshUI();
        }

        private void LoseSample()
        {
            Post("#SSS_Tank_Lost", 5f, sampleLabel);
            ClearSample();
        }

        private void Seal()
        {
            PartResource ore = Ore;
            if (ore == null || !ore.flowState) return;   // already locked (possibly by the player): leave it that way
            restoreFlowOnClear = true;
            ore.flowState = false;
        }

        private void Unseal()
        {
            PartResource ore = Ore;
            if (ore == null || !restoreFlowOnClear) return;
            restoreFlowOnClear = false;
            ore.flowState = true;
        }

        /// <summary>The player opened the padlock on a sample tank. Warn once; the FixedUpdate backstop does the rest.</summary>
        private void OnFlowStateChange(GameEvents.HostedFromToAction<PartResource, bool> data)
        {
            if (data.host == null || data.host.part != part || data.host.resourceName != OreName) return;
            if (data.to && HasSample)
            {
                restoreFlowOnClear = false;   // their choice now; don't fight it later
                Post("#SSS_Tank_Unsealed", 5f, sampleAmount.ToString("0"));
            }
        }

        // =====================================================================================
        // Lab study (driven by ModuleSampleStudy on the lab part)
        // =====================================================================================

        public void BeginStudy()
        {
            studying = true;
            RefreshUI();
        }

        /// <summary>Removes up to `want` units of the sample's ore. Ore and the claim drop together, so the label stays valid.</summary>
        public double ConsumeForStudy(double want)
        {
            PartResource ore = Ore;
            if (ore == null) return 0.0;
            double take = Math.Min(want, Math.Min(sampleAmount, ore.amount));
            ore.amount -= take;
            sampleAmount -= take;
            if (sampleAmount < 1e-6) sampleAmount = 0.0;
            return take;
        }

        /// <summary>completed = the study finished (the label goes). Otherwise the remaining ore keeps the label.</summary>
        public void EndStudy(bool completed)
        {
            studying = false;
            if (completed || sampleAmount <= 0.0) ClearSample();
            else RefreshUI();
        }

        // =====================================================================================
        // Results dialog (stock ExperimentsResultDialog, the same page ModuleScienceContainer builds)
        // =====================================================================================

        [KSPEvent(guiActive = false, guiName = "#SSS_Tank_Review")]
        public void ReviewSample()
        {
            if (sampleData == null || studying) return;
            ExperimentResultDialogPage page = new ExperimentResultDialogPage(
                part, sampleData, sampleData.baseTransmitValue, sampleData.transmitBonus,
                false, string.Empty, false, new ScienceLabSearch(vessel, sampleData),
                OnDialogDiscard, OnDialogKeep, OnDialogTransmit, OnDialogSendToLab);
            ExperimentsResultDialog.DisplayResult(page);
        }

        /// <summary>Discard drops the label and the data. The ore stays in the tank as ordinary ore.</summary>
        private void OnDialogDiscard(ScienceData data)
        {
            Post("#SSS_Tank_Discarded", 4f, sampleLabel);
            ClearSample();
        }

        private void OnDialogKeep(ScienceData data) { }

        private void OnDialogTransmit(ScienceData data)
        {
            Post("#SSS_Tank_NoTransmit", 5f);   // data stays; Review reopens the dialog
        }

        private void OnDialogSendToLab(ScienceData data)
        {
            if (SampleRegistry.IsStudied(data.subjectID)) { Post("#SSS_Study_AlreadyStudied", 5f); return; }

            ModuleSampleStudy study = ModuleSampleStudy.FindAvailable(vessel, data, out string reasonKey);
            if (study == null)
            {
                if (reasonKey != null) Post(reasonKey, 4f);
                else new ScienceLabSearch(vessel, data).PostErrorToScreen();   // stock's own explanation
                return;
            }
            study.Begin(this);
        }

        // =====================================================================================
        // Transfer: target selection (stock PartItemTransfer flow, same as science data transfer)
        // =====================================================================================

        [KSPEvent(guiActive = false, guiName = "#SSS_Tank_TransferOut")]
        public void TransferSampleOut()
        {
            if (!HasSample || Busy) return;

            // Same control check as the stock resource transfer buttons.
            ControlTypes lockType = UIPartActionResourceTransfer.transferRequiresFullControl
                ? (ControlTypes)576460752303423488UL
                : (ControlTypes)4096UL;
            if (!InputLockManager.IsUnlocked(lockType)) return;

            SampleTransfer.Create(part, this, sampleAmount, OnMoveDismiss);
        }

        private void OnMoveDismiss(PartItemTransfer.DismissAction action, Part target)
        {
            if (action != PartItemTransfer.DismissAction.ItemMoved || target == null) return;

            ModuleSampleTank t = target.FindModuleImplementing<ModuleSampleTank>();
            if (t == null || !t.CanAccept(sampleAmount, out _)) return;

            transitTarget = t;
            transitTargetId = target.persistentId;
            transitMoved = 0.0;
            t.BeginReceiving();
            RefreshUI();
        }

        // =====================================================================================
        // Transfer: pumping at stock speed
        // =====================================================================================

        private void StepTransit(double dt)
        {
            ModuleSampleTank t = transitTarget;
            if (t == null || t.part == null || t.vessel != vessel) { AbortTransit(); return; }

            PartResource src = Ore;
            PartResource dst = t.Ore;
            if (src == null || dst == null) { AbortTransit(); return; }

            double step = dst.maxAmount / pumpSeconds * dt;
            step = Math.Min(step, sampleAmount - transitMoved);
            step = Math.Min(step, src.amount);
            step = Math.Min(step, dst.maxAmount - dst.amount);

            if (step > 0.0)
            {
                // Same pair of calls as UIPartActionResourceTransfer.UpdateItem.
                t.part.TransferResource(dst, step, part);
                part.TransferResource(src, -step, t.part);
                transitMoved += step;
            }

            if (transitMoved >= sampleAmount - 1e-6) CompleteTransit();
            else if (step <= 0.0) AbortTransit();   // stalled: source ran dry or target filled from elsewhere
        }

        private void CompleteTransit()
        {
            ModuleSampleTank t = transitTarget;
            t.EndReceiving(false);
            t.SetSample(sampleLabel, sampleAmount, sampleData);   // data moves with the ore
            string title = t.part.partInfo.title;

            ClearTransit();
            ClearSample();
            Post("#SSS_Tank_Moved", 5f, title);
        }

        /// <summary>Puts the ore that already moved back in the source. The label never left the source.</summary>
        private void AbortTransit()
        {
            ModuleSampleTank t = transitTarget;
            PartResource src = Ore;
            if (t != null && t.part != null && t.Ore != null && src != null)
            {
                double back = Math.Min(transitMoved, t.Ore.amount);
                t.Ore.amount -= back;
                src.amount = Math.Min(src.maxAmount, src.amount + back);
                t.EndReceiving(true);
            }
            ClearTransit();
            Post("#SSS_Tank_Aborted", 3f);
            RefreshUI();
        }

        private void ClearTransit()
        {
            transitTarget = null;
            transitTargetId = 0;
            transitMoved = 0.0;
        }

        /// <summary>A save landed mid-transfer. Finish it instantly if the target is still aboard, otherwise roll back.</summary>
        private void ResumeTransitAfterLoad()
        {
            Part targetPart = vessel != null ? vessel.parts.Find(p => p.persistentId == transitTargetId) : null;
            ModuleSampleTank t = targetPart != null ? targetPart.FindModuleImplementing<ModuleSampleTank>() : null;
            PartResource src = Ore;

            if (t != null && t.Ore != null && src != null)
            {
                double remaining = Math.Min(sampleAmount - transitMoved, src.amount);
                remaining = Math.Min(remaining, t.Ore.maxAmount - t.Ore.amount);
                src.amount -= remaining;
                t.Ore.amount += remaining;
                transitTarget = t;
                t.receiving = true;   // transient flag isn't persisted; CompleteTransit clears it
                CompleteTransit();
                return;
            }

            if (src != null) src.amount = Math.Min(src.maxAmount, src.amount + transitMoved);
            ClearTransit();
        }

        // =====================================================================================
        // UI
        // =====================================================================================

        public void RefreshUI()
        {
            bool inTransit = transitTarget != null || receiving;
            Fields[nameof(sampleStatus)].guiActive = HasSample || inTransit;
            if (inTransit) sampleStatus = Localizer.Format("#SSS_Tank_InTransit");
            else if (studying) sampleStatus = Localizer.Format("#SSS_Tank_Studying", sampleLabel);
            else if (HasSample) sampleStatus = Localizer.Format("#SSS_Tank_Status", sampleLabel, sampleAmount.ToString("0"));

            Events[nameof(TransferSampleOut)].guiActive = HasSample && !Busy;
            Events[nameof(ReviewSample)].guiActive = sampleData != null && !Busy;
            MonoUtilities.RefreshPartContextWindow(part);
        }

        private static void Post(string key, float seconds, params object[] args)
        {
            ScreenMessages.PostScreenMessage(Localizer.Format(key, args), seconds, ScreenMessageStyle.UPPER_CENTER);
        }

        public override string GetModuleDisplayName() => Localizer.Format("#SSS_Tank_ModuleName");
    }
}
