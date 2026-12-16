using KSP.Localization;
using UnityEngine;

namespace SimpleSampleScience
{
    /// <summary>
    /// Drill-side sampler. With the drill deployed, "Take Sample" opens the stock targeting flow for a tank with
    /// sampleSize units of free space, then runs a short drilling cycle that puts sampleSize units of fresh Ore into
    /// that tank and labels it with where it came from. When the cycle ends the result is created, CC-visible
    /// OnExperimentDeployed fires, and the stock results dialog opens.
    ///
    /// Two sites:
    ///   Surface  - landed, drill touching ground, surface Ore present. Subject per body and biome (sss_coreSample).
    ///   Asteroid - an asteroid is part of the vessel (grappled) and has Ore. Subject per asteroid (sss_asteroidSample).
    ///
    /// Implements IAnimatedModule so the drill's ModuleAnimationGroup plays its active animation while sampling.
    /// </summary>
    public class ModuleSampleDrill : PartModule, IAnimatedModule
    {
        private const string EcName = "ElectricCharge";
        private const int TerrainLayerMask = 32768;   // same layer mask as ModuleResourceHarvester.CheckForImpact
        private const double MaxSrfSpeed = 10.0;      // same limit as ModuleResourceHarvester.PrepareRecipe

        // ---- config ----
        [KSPField] public double sampleSize = 75.0;
        [KSPField] public double sampleSeconds = 15.0;
        [KSPField] public double ecPerSecond = -1.0;    // -1 = use the part's own drill ElectricCharge ratio

        // ---- persistent cycle state ----
        [KSPField(isPersistant = true)] public bool sampling;
        [KSPField(isPersistant = true)] public uint targetId;            // Part.persistentId of the receiving tank
        [KSPField(isPersistant = true)] public double deposited;

        // ---- persistent site, fixed when the player presses the button ----
        [KSPField(isPersistant = true)] public bool siteIsAsteroid;
        [KSPField(isPersistant = true)] public string siteExperiment = string.Empty;
        [KSPField(isPersistant = true)] public int siteSituation;
        [KSPField(isPersistant = true)] public string siteBody = string.Empty;
        [KSPField(isPersistant = true)] public string siteBiome = string.Empty;
        [KSPField(isPersistant = true)] public string siteBiomeDisplay = string.Empty;
        [KSPField(isPersistant = true)] public string siteLabel = string.Empty;

        [KSPField(guiActive = false, guiName = "#SSS_Drill_Field")]
        public string drillStatus = string.Empty;

        private ModuleResourceHarvester harvester;      // surface drill (null on asteroid-only drills)
        private bool hasAsteroidDrill;
        private ModuleAnimationGroup animGroup;
        private Transform impactTransform;
        private ModuleSampleTank target;

        private ModuleAsteroid asteroidCache;
        private int asteroidCachePartCount = -1;

        private bool Deployed => animGroup == null || animGroup.isDeployed;

        // =====================================================================================
        // Lifecycle
        // =====================================================================================

        public override void OnStart(StartState state)
        {
            if (!HighLogic.LoadedSceneIsFlight) return;

            var harvesters = part.FindModulesImplementing<ModuleResourceHarvester>();
            for (int i = 0; i < harvesters.Count; i++)
            {
                if (harvesters[i].HarvesterType == 0 && harvesters[i].ResourceName == ModuleSampleTank.OreName)
                {
                    harvester = harvesters[i];
                    break;
                }
            }
            hasAsteroidDrill = part.FindModuleImplementing<ModuleAsteroidDrill>() != null;

            animGroup = part.FindModuleImplementing<ModuleAnimationGroup>();
            if (harvester != null && !string.IsNullOrEmpty(harvester.ImpactTransform))
                impactTransform = part.FindModelTransform(harvester.ImpactTransform);

            if (ecPerSecond < 0.0) ecPerSecond = DrillEcRatio();
        }

        public void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || !sampling) return;

            // Resolve the tank after load. Its sealed state persisted on the tank; only the transient flag needs setting.
            if (target == null)
            {
                Part p = vessel.parts.Find(x => x.persistentId == targetId);
                target = p != null ? p.FindModuleImplementing<ModuleSampleTank>() : null;
                if (target == null) { Abort("#SSS_Drill_Interrupted"); return; }
                target.BeginReceiving();
            }

            if (target.part == null || target.vessel != vessel) { Abort("#SSS_Drill_Interrupted"); return; }
            if (!CheckConditions(siteIsAsteroid, out string reason)) { Abort(reason); return; }

            double dt = TimeWarp.fixedDeltaTime;

            if (ecPerSecond > 0.0)
            {
                double need = ecPerSecond * dt;
                double got = part.RequestResource(EcName, need);
                if (got < need * 0.999) { Abort("#SSS_Drill_NoPower"); return; }
            }

            PartResource ore = target.OreResource;
            double step = sampleSize / sampleSeconds * dt;
            step = System.Math.Min(step, sampleSize - deposited);
            step = System.Math.Min(step, ore.maxAmount - ore.amount);
            if (step <= 0.0) { Abort("#SSS_Drill_Interrupted"); return; }

            ore.amount += step;   // fresh ore straight into the sealed tank
            deposited += step;

            if (deposited >= sampleSize - 1e-6) Finish();
        }

        public override void OnUpdate()
        {
            bool atSite = vessel.Landed || AttachedAsteroid() != null;
            Events[nameof(TakeSample)].guiActive = !sampling && Deployed && atSite;
            Events[nameof(StopSample)].guiActive = sampling;
            Fields[nameof(drillStatus)].guiActive = sampling;
            if (sampling) drillStatus = Localizer.Format("#SSS_Drill_Progress", (deposited / sampleSize * 100.0).ToString("0"));
        }

        // =====================================================================================
        // Buttons
        // =====================================================================================

        [KSPEvent(guiActive = false, guiName = "#SSS_Drill_Take")]
        public void TakeSample()
        {
            if (sampling) return;
            if (!ResolveSite(out string reason)) { Post(reason, 3f); return; }

            ScienceSubject subject = SampleScience.GetSubject(siteExperiment, (ExperimentSituations)siteSituation,
                                                              siteBody, siteBiome, siteBiomeDisplay);
            if (subject != null && SampleRegistry.IsStudied(subject.id))
            {
                Post("#SSS_Drill_AlreadyStudied", 4f);
                return;
            }

            SampleTransfer.Create(part, null, sampleSize, OnTargetChosen);
        }

        [KSPEvent(guiActive = false, guiName = "#SSS_Drill_Stop")]
        public void StopSample()
        {
            if (sampling) Abort("#SSS_Drill_Stopped");
        }

        private void OnTargetChosen(PartItemTransfer.DismissAction action, Part p)
        {
            if (action != PartItemTransfer.DismissAction.ItemMoved || p == null) return;

            ModuleSampleTank tank = p.FindModuleImplementing<ModuleSampleTank>();
            if (tank == null || !tank.CanAccept(sampleSize, out _)) return;
            if (!CheckConditions(siteIsAsteroid, out string reason)) { Post(reason, 3f); return; }

            target = tank;
            targetId = p.persistentId;
            deposited = 0.0;
            sampling = true;
            tank.BeginReceiving();
            Post("#SSS_Drill_Started", 3f, p.partInfo.title);
        }

        // =====================================================================================
        // Cycle end
        // =====================================================================================

        private void Finish()
        {
            ModuleSampleTank tank = target;
            tank.EndReceiving(false);

            ScienceSubject subject = SampleScience.GetSubject(siteExperiment, (ExperimentSituations)siteSituation,
                                                              siteBody, siteBiome, siteBiomeDisplay);
            ScienceData data = SampleScience.CreateData(subject, siteExperiment, tank.part);
            tank.SetSample(siteLabel, sampleSize, data);
            string title = tank.part.partInfo.title;
            ClearCycle();
            Post("#SSS_Drill_Taken", 5f, title);

            if (data == null) return;
            GameEvents.OnExperimentDeployed.Fire(data);   // the moment stock experiments fire it; CC listens here
            if (vessel == FlightGlobals.ActiveVessel) tank.ReviewSample();
        }

        /// <summary>Any ore already dug stays in the tank as ordinary ore; only the label is withheld.</summary>
        private void Abort(string reasonKey)
        {
            if (target != null && target.part != null) target.EndReceiving(true);
            ClearCycle();
            Post(reasonKey, 4f);
        }

        private void ClearCycle()
        {
            sampling = false;
            target = null;
            targetId = 0;
            deposited = 0.0;
        }

        // =====================================================================================
        // Site and conditions
        // =====================================================================================

        /// <summary>Picks the site (an attached asteroid wins over the ground) and fixes its subject fields.</summary>
        private bool ResolveSite(out string reasonKey)
        {
            ModuleAsteroid asteroid = AttachedAsteroid();
            bool isAsteroid = asteroid != null;
            if (!CheckConditions(isAsteroid, out reasonKey)) return false;

            CelestialBody body = vessel.mainBody;
            siteIsAsteroid = isAsteroid;
            siteBody = body.name;

            if (isAsteroid)
            {
                siteExperiment = SampleScience.AsteroidExperimentId;
                siteSituation = (int)ScienceUtil.GetExperimentSituation(vessel);
                siteBiome = "Ast" + asteroid.seed;
                siteBiomeDisplay = AsteroidDisplayName(asteroid);
                siteLabel = Localizer.Format("#SSS_Label_Asteroid", siteBiomeDisplay);
            }
            else
            {
                siteExperiment = SampleScience.SurfaceExperimentId;
                siteSituation = (int)ExperimentSituations.SrfLanded;
                siteBiome = ScienceUtil.GetExperimentBiome(body, vessel.latitude, vessel.longitude);
                siteBiomeDisplay = ScienceUtil.GetBiomedisplayName(body, siteBiome);
                siteLabel = Localizer.Format("#SSS_Label_Surface", body.displayName.LocalizeRemoveGender(), siteBiomeDisplay);
            }
            return true;
        }

        private bool CheckConditions(bool asteroid, out string reasonKey)
        {
            reasonKey = null;
            if (vessel == null) { reasonKey = "#SSS_Drill_Interrupted"; return false; }
            if (!Deployed) { reasonKey = "#SSS_Drill_NeedDeployed"; return false; }

            if (asteroid)
            {
                if (!hasAsteroidDrill) { reasonKey = "#SSS_Drill_NoAsteroidDrill"; return false; }
                ModuleAsteroid a = AttachedAsteroid();
                if (a == null) { reasonKey = "#SSS_Drill_NoAsteroid"; return false; }
                if (!AsteroidHasOre(a)) { reasonKey = "#SSS_Drill_AsteroidNoOre"; return false; }
                return true;
            }

            if (harvester == null) { reasonKey = "#SSS_Drill_NoDrill"; return false; }
            if (!vessel.Landed) { reasonKey = "#SSS_Drill_NeedLanded"; return false; }
            if (vessel.horizontalSrfSpeed > MaxSrfSpeed) { reasonKey = "#SSS_Drill_Moving"; return false; }

            // Stock skips its ground-contact raycast at high warp too (the vessel is packed).
            if (!vessel.packed && impactTransform != null)
            {
                Ray ray = new Ray(impactTransform.position, impactTransform.forward);
                if (!UnityEngine.Physics.Raycast(ray, out _, harvester.ImpactRange, TerrainLayerMask))
                { reasonKey = "#SSS_Drill_NoGround"; return false; }
            }

            AbundanceRequest request = new AbundanceRequest
            {
                Altitude = vessel.altitude,
                BodyId = vessel.mainBody.flightGlobalsIndex,
                CheckForLock = false,
                Latitude = vessel.latitude,
                Longitude = vessel.longitude,
                ResourceType = HarvestTypes.Planetary,
                ResourceName = ModuleSampleTank.OreName
            };
            float abundance = ResourceMap.Instance.GetAbundance(request);
            if (abundance < 1e-9f || abundance < harvester.HarvestThreshold) { reasonKey = "#SSS_Drill_NoOre"; return false; }

            return true;
        }

        /// <summary>An asteroid that is part of this vessel (grappled). Cached until the part count changes.</summary>
        private ModuleAsteroid AttachedAsteroid()
        {
            if (vessel == null) return null;
            int count = vessel.parts.Count;
            if (count != asteroidCachePartCount)
            {
                asteroidCachePartCount = count;
                asteroidCache = vessel.FindPartModuleImplementing<ModuleAsteroid>();
            }
            return asteroidCache;
        }

        private static bool AsteroidHasOre(ModuleAsteroid a)
        {
            // Verify ModuleAsteroidResource's field names (resourceName, abundance) in your Assembly-CSharp.
            var resources = a.part.FindModulesImplementing<ModuleAsteroidResource>();
            for (int i = 0; i < resources.Count; i++)
                if (resources[i].resourceName == ModuleSampleTank.OreName && resources[i].abundance > 0f) return true;
            return false;
        }

        private static string AsteroidDisplayName(ModuleAsteroid a)
        {
            // Verify ModuleAsteroid.AsteroidName exists in your Assembly-CSharp. If not, use the seed fallback alone.
            return !string.IsNullOrEmpty(a.AsteroidName) ? a.AsteroidName : "#" + a.seed;
        }

        private double DrillEcRatio()
        {
            var drills = part.FindModulesImplementing<BaseDrill>();
            for (int d = 0; d < drills.Count; d++)
            {
                var inputs = drills[d].inputList;
                if (inputs == null) continue;
                for (int i = 0; i < inputs.Count; i++)
                    if (inputs[i].ResourceName == EcName) return inputs[i].Ratio;
            }
            return 0.0;
        }

        // =====================================================================================
        // IAnimatedModule: lets ModuleAnimationGroup run the active animation while sampling. Deploy state is read from
        // animGroup.isDeployed instead, so these stay passive and load order can't cancel a saved mid-drill cycle.
        // =====================================================================================

        public void EnableModule() { }
        public void DisableModule() { }
        public bool ModuleIsActive() => sampling;
        public bool IsSituationValid() => vessel != null && (vessel.Landed || AttachedAsteroid() != null);

        private static void Post(string key, float seconds, params object[] args)
        {
            ScreenMessages.PostScreenMessage(Localizer.Format(key, args), seconds, ScreenMessageStyle.UPPER_CENTER);
        }

        public override string GetModuleDisplayName() => Localizer.Format("#SSS_Drill_ModuleName");
    }
}
