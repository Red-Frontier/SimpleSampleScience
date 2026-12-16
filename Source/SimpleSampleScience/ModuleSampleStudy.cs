using System;
using KSP.Localization;

namespace SimpleSampleScience
{
    /// <summary>
    /// Lab-side converter. "Send to Lab" on a sample's results dialog assigns the sample's tank to a lab that has this
    /// module. While running it draws ElectricCharge (INPUT_RESOURCE in the cfg) and uses up the sample's ore at
    /// sampleAtStart / studySeconds per second, scaled by the converter's TimeFactor, so power shortages, warp and
    /// post-load catch-up behave like any stock converter.
    ///
    /// The sample's lab value goes into the lab's stored data, the same pool stock experiments land in, so the lab's
    /// own Research converter turns it into science. feedDuringStudy = true adds it in step with the ore used;
    /// false adds it all when the study completes.
    ///
    /// Don't define FixedUpdate/Update in this class: BaseConverter does its work there, and Unity would call ours instead.
    /// </summary>
    public class ModuleSampleStudy : BaseConverter
    {
        [KSPField] public double studySeconds = 300.0;
        [KSPField] public double labValueMultiplier = 1.0;   // scales lab data without touching the experiment's own value
        [KSPField] public bool feedDuringStudy = true;

        [KSPField(isPersistant = true)] public uint tankId;
        [KSPField(isPersistant = true)] public double sampleAtStart;
        [KSPField(isPersistant = true)] public double labValueTotal;
        [KSPField(isPersistant = true)] public double dataAdded;

        [KSPField(guiActive = false, guiName = "#SSS_Study_Field")]
        public string studyStatus = string.Empty;

        private ModuleScienceLab lab;
        private ModuleSampleTank tank;
        private ConversionRecipe recipe;

        public ModuleScienceLab Lab => lab != null ? lab : (lab = part.FindModuleImplementing<ModuleScienceLab>());
        public bool HasAssignment => tankId != 0;

        // =====================================================================================
        // Assignment
        // =====================================================================================

        /// <summary>First lab on the vessel that is free and would accept this data under stock ScienceLabSearch rules.</summary>
        public static ModuleSampleStudy FindAvailable(Vessel v, ScienceData data, out string reasonKey)
        {
            reasonKey = null;
            bool anyBusy = false;
            var studies = v.FindPartModulesImplementing<ModuleSampleStudy>();
            for (int i = 0; i < studies.Count; i++)
            {
                ModuleSampleStudy m = studies[i];
                ModuleScienceLab l = m.Lab;
                if (l == null) continue;
                if (m.HasAssignment) { anyBusy = true; continue; }

                data.labValue = (float)(SampleScience.LabValue(l, data) * m.labValueMultiplier);
                if (l.IsOperational() && !l.processingData && !l.ExperimentData.Contains(data.subjectID)
                    && data.labValue + l.dataStored <= l.dataStorage)
                    return m;
            }
            if (anyBusy) reasonKey = "#SSS_Study_LabBusy";
            return null;
        }

        public void Begin(ModuleSampleTank sampleTank)
        {
            tank = sampleTank;
            tankId = sampleTank.part.persistentId;
            sampleAtStart = sampleTank.sampleAmount;
            dataAdded = 0.0;

            // A sample that was partly studied before (abandoned) only carries its remaining share of the value.
            ScienceData data = sampleTank.SampleData;
            double fraction = sampleTank.sampleSize > 0.0 ? Math.Min(1.0, sampleTank.sampleAmount / sampleTank.sampleSize) : 1.0;
            labValueTotal = data != null ? SampleScience.LabValue(Lab, data) * labValueMultiplier * fraction : 0.0;

            sampleTank.BeginStudy();
            StartResourceConverter();
            Post("#SSS_Study_Started", 4f, sampleTank.Label);
        }

        [KSPEvent(guiActive = false, guiName = "#SSS_Study_Abandon")]
        public void AbandonStudy()
        {
            // Data already added stays in the lab. The ore already used is gone; what's left keeps its label.
            if (ResolveTank()) tank.EndStudy(false);
            StopResourceConverter();
            ClearAssignment();
            Post("#SSS_Study_Abandoned", 4f);
        }

        private bool ResolveTank()
        {
            if (tank != null && tank.part != null) return true;
            tank = null;
            if (!HasAssignment || vessel == null) return false;
            Part p = vessel.parts.Find(x => x.persistentId == tankId);
            tank = p != null ? p.FindModuleImplementing<ModuleSampleTank>() : null;
            return tank != null;
        }

        private void ClearAssignment()
        {
            tank = null;
            tankId = 0;
            sampleAtStart = 0.0;
            labValueTotal = 0.0;
            dataAdded = 0.0;
        }

        // =====================================================================================
        // Converter
        // =====================================================================================

        protected override ConversionRecipe PrepareRecipe(double deltaTime)
        {
            if (!IsActivated) return null;

            if (!HasAssignment)
            {
                status = Localizer.Format("#SSS_Study_NoSample");
                StopResourceConverter();
                return null;
            }

            // An undocked tank pauses the study rather than ending it, so the player can dock it back.
            if (!ResolveTank()) { status = Localizer.Format("#SSS_Study_NotConnected"); return null; }

            ModuleScienceLab l = Lab;
            if (l == null || !l.IsOperational()) { status = Localizer.Format("#SSS_Study_NeedCrew"); return null; }

            // Pause rather than lose data when the lab can't take what's coming; resumes as Research drains storage.
            double incoming = feedDuringStudy ? 0.01 : labValueTotal - dataAdded;
            if (labValueTotal > 0.0 && l.dataStored + incoming > l.dataStorage)
            {
                status = Localizer.Format("#SSS_Study_LabFull");
                return null;
            }

            if (recipe == null)
            {
                recipe = new ConversionRecipe();
                recipe.Inputs.AddRange(inputList);
            }
            return recipe;
        }

        protected override void PostProcess(ConverterResults result, double deltaTime)
        {
            base.PostProcess(result, deltaTime);
            if (tank == null || result.TimeFactor <= 0.0 || studySeconds <= 0.0 || sampleAtStart <= 0.0) return;

            double used = tank.ConsumeForStudy(sampleAtStart / studySeconds * result.TimeFactor);
            if (feedDuringStudy && used > 0.0) AddData(labValueTotal * used / sampleAtStart);

            if (tank.sampleAmount <= 1e-6) Complete();
        }

        private void AddData(double amount)
        {
            ModuleScienceLab l = Lab;
            if (l == null || labValueTotal <= 0.0) return;
            amount = Math.Min(amount, labValueTotal - dataAdded);
            amount = Math.Min(amount, l.dataStorage - l.dataStored);
            if (amount <= 0.0) return;
            l.dataStored += (float)amount;
            dataAdded += amount;
        }

        private void Complete()
        {
            AddData(labValueTotal - dataAdded);   // all of it when feedDuringStudy is off; any rounding remainder when on

            ScienceData data = tank.SampleData;
            if (data != null)
            {
                ModuleScienceLab l = Lab;
                if (l != null && !l.ExperimentData.Contains(data.subjectID)) l.ExperimentData.Add(data.subjectID);
                SampleRegistry.MarkStudied(data.subjectID);
            }

            double total = dataAdded;
            tank.EndStudy(true);
            StopResourceConverter();
            ClearAssignment();
            Post("#SSS_Study_Complete", 5f, total.ToString("0.0"));
        }

        public override bool IsSituationValid() => true;

        // =====================================================================================
        // UI
        // =====================================================================================

        public override void OnUpdate()
        {
            base.OnUpdate();

            // Hide the stock Start button when no sample is assigned.
            if (!HasAssignment) Events["StartResourceConverter"].active = false;
            Events[nameof(AbandonStudy)].guiActive = HasAssignment;

            Fields[nameof(studyStatus)].guiActive = HasAssignment;
            if (HasAssignment && tank != null && sampleAtStart > 0.0)
                studyStatus = Localizer.Format("#SSS_Study_Progress",
                    ((1.0 - tank.sampleAmount / sampleAtStart) * 100.0).ToString("0"),
                    dataAdded.ToString("0.0"), labValueTotal.ToString("0.0"));
        }

        public override string GetInfo() => Localizer.Format("#SSS_Study_Info", (studySeconds / 60.0).ToString("0.#"));
        public override string GetModuleDisplayName() => Localizer.Format("#SSS_Study_ModuleName");

        private static void Post(string key, float seconds, params object[] args)
        {
            ScreenMessages.PostScreenMessage(Localizer.Format(key, args), seconds, ScreenMessageStyle.UPPER_CENTER);
        }
    }
}
