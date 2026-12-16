using System;
using System.Collections.Generic;

namespace SimpleSampleScience
{
    /// <summary>Science-side helpers: subjects, ScienceData, and the lab value stock would give a result.</summary>
    public static class SampleScience
    {
        public const string SurfaceExperimentId = "sss_coreSample";
        public const string AsteroidExperimentId = "sss_asteroidSample";

        /// <summary>
        /// Registers (or fetches) a subject. Null in sandbox, where R&D doesn't exist, or if the experiment isn't defined.
        /// Surface subjects: sss_coreSample@[Body]SrfLanded[Biome].
        /// Asteroid subjects: sss_asteroidSample@[Body][Situation]Ast[seed], so each asteroid is its own subject.
        /// </summary>
        public static ScienceSubject GetSubject(string experimentId, ExperimentSituations situation,
                                                string bodyName, string biome, string biomeDisplay)
        {
            if (ResearchAndDevelopment.Instance == null) return null;
            ScienceExperiment exp = ResearchAndDevelopment.GetExperiment(experimentId);
            CelestialBody body = FlightGlobals.GetBodyByName(bodyName);
            if (exp == null || body == null) return null;
            return ResearchAndDevelopment.GetExperimentSubject(exp, situation, body, biome, biomeDisplay);
        }

        /// <summary>xmitValue 0: samples can't be transmitted, so the results dialog shows 0% on the transmit button.</summary>
        public static ScienceData CreateData(ScienceSubject subject, string experimentId, Part host)
        {
            if (subject == null) return null;
            ScienceExperiment exp = ResearchAndDevelopment.GetExperiment(experimentId);
            if (exp == null) return null;
            return new ScienceData(exp.baseValue * exp.dataScale, 0f, 0f, subject.id, subject.title, false, host.flightID);
        }

        /// <summary>ExperimentResultDialogPage.UpdatePageLabValue, but for a specific lab rather than the active vessel's first one.</summary>
        public static float LabValue(ModuleScienceLab lab, ScienceData data)
        {
            ScienceSubject subject = ResearchAndDevelopment.GetSubjectByID(data.subjectID);
            if (subject == null || lab == null || lab.vessel == null) return 0f;

            float value = ResearchAndDevelopment.GetReferenceDataValue(data.dataAmount, subject)
                          * HighLogic.CurrentGame.Parameters.Career.ScienceGainMultiplier;

            Vessel v = lab.vessel;
            if (v.Landed) value *= 1f + lab.SurfaceBonus;
            if (data.subjectID.Contains(v.mainBody.bodyName)) value *= 1f + lab.ContextBonus;
            if ((v.Landed || v.Splashed) && v.mainBody == FlightGlobals.GetHomeBody()) value *= lab.homeworldMultiplier;
            return (float)Math.Round(value);
        }
    }

    /// <summary>
    /// Save-wide record of subjects a lab has finished studying. A lab's own ExperimentData list only covers that
    /// lab; this makes "once per site" hold for the whole save. The drill checks it before drilling.
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION)]
    public class SampleRegistry : ScenarioModule
    {
        private static readonly HashSet<string> studied = new HashSet<string>();

        public static bool IsStudied(string subjectId) => !string.IsNullOrEmpty(subjectId) && studied.Contains(subjectId);

        public static void MarkStudied(string subjectId)
        {
            if (!string.IsNullOrEmpty(subjectId)) studied.Add(subjectId);
        }

        // OnLoad also runs with an empty node for a save that has none yet, which clears the last save's entries.
        public override void OnLoad(ConfigNode node)
        {
            studied.Clear();
            foreach (string id in node.GetValues("studied")) studied.Add(id);
        }

        public override void OnSave(ConfigNode node)
        {
            foreach (string id in studied) node.AddValue("studied", id);
        }
    }
}
