# Simple Sample Science

Drill a core sample, carry it home in an ore tank, and study it in a lab.

Any stock surface drill can take a **core sample** from the ground it's standing on, and any asteroid drill can take an **asteroid sample** from a grappled asteroid. The sample is real ore sitting in a real tank: it has mass, it can be moved between tanks, and it can be lost. A science lab studies it into lab data, which the lab's normal Research turns into science.

Requires **Module Manager**. KSP 1.12.

## How to play

1. **Take a sample.** Land with a surface drill, or grapple an asteroid and bring an asteroid drill. Deploy the drill and press **Take Sample**. Pick a tank with 75 units of free space. The drill runs for about 15 seconds, drawing its usual power, and fills that tank with 75 units of fresh ore.
2. **Read the result.** The stock results dialog opens with what the sample shows. *Keep* holds it, *Discard* lets the ore go back to ordinary ore, and *Transmit* is refused: samples have to be studied, not radioed.
3. **Carry it.** The tank is locked with the stock flow padlock, so ISRU and drills leave it alone. **Transfer Sample** moves it to another tank at the stock pump rate, using the same targeting as moving science data. If you open the padlock yourself and something draws the tank below 75 units, the sample is gone.
4. **Study it.** With a crewed lab on the same vessel, press **Review Sample**, then **Send to Lab**. The lab uses the sample's ore over about 5 minutes and adds the sample's lab data as it goes. Research then turns that data into science like anything else in the lab.

Each site can be studied once per save: once per body and biome for core samples, and once per asteroid (per body and situation) for asteroid samples. The drill refuses to sample a site that's already been studied.

## Files

```
GameData/SimpleSampleScience/
  Plugins/SimpleSampleScience.dll
  Patches/SSS_Parts.cfg          Module Manager patches: ore tanks, drills, labs (all tuning lives here)
  Science/SSS_Experiments.cfg    sss_coreSample and sss_asteroidSample, with RESULTS per body
  Localization/en-us.cfg         every player-facing string
  SSS_Settings.cfg               author tool switch
  SimpleSampleScience.version    KSP-AVC
Source/SimpleSampleScience/      C# source and csproj
```

## Tuning (Patches/SSS_Parts.cfg)

| Module | Field | Default | Effect |
|---|---|---|---|
| ModuleSampleTank | sampleSize | 75 | Ore one sample claims. Keep equal to the drill's. |
| ModuleSampleTank | pumpSeconds | 20 | Transfer speed (stock: a full receiving tank in 20 s). |
| ModuleSampleDrill | sampleSize | 75 | Ore one drilling cycle produces. |
| ModuleSampleDrill | sampleSeconds | 15 | Length of a drilling cycle. |
| ModuleSampleDrill | ecPerSecond | -1 | -1 uses the drill's own ElectricCharge rate. |
| ModuleSampleStudy | studySeconds | 300 | Time to study a full sample. |
| ModuleSampleStudy | labValueMultiplier | 1 | Scales lab data without changing the result's science value. |
| ModuleSampleStudy | feedDuringStudy | true | false = all lab data arrives when the study ends. |
| ModuleSampleStudy | INPUT_RESOURCE | 5 EC/s | Study power draw. |

Lab data is about `baseValue × the body's science multiplier × lab bonuses`. The lab bonuses are stock: +10% for a landed lab, +25% when the lab is at the sample's body, ×0.1 for a lab landed on Kerbin. So a Kerbin core sample is worth very little in a lab, on purpose.

## Results text

`Science/SSS_Experiments.cfg` has a result for every stock body with a surface, plus three random asteroid results. RESULTS keys are looked up most specific first: `<Body>SrfLanded<Biome>`, then `<Body>SrfLanded`, then `default`.

**Per-biome results and planet packs.** Biome lists aren't typed in by hand. Set `writeResultsSkeleton = true` in `SSS_Settings.cfg` and visit the Space Center once. Two files appear in `PluginData/`: RESULTS keys for every body and biome currently installed, and matching localization keys with placeholder text. Paste the lines you want into the experiment and localization files. Install OPM or any other planet pack and run it again to get that pack's lists. Turn the switch back off afterwards.

## For mod authors

* **Experiments:** `sss_coreSample` (subjects `sss_coreSample@<Body>SrfLanded<Biome>`) and `sss_asteroidSample` (subjects `sss_asteroidSample@<Body><Situation>Ast<seed>`).
* **Events:** `GameEvents.OnExperimentDeployed` fires when a sample's result is created, the same moment a stock experiment fires it. Contract Configurator's `CollectScience` with `experiment = sss_coreSample` works.
* **Lab data:** goes into `ModuleScienceLab.dataStored`, and the subject is added to that lab's `ExperimentData`, as with stock lab processing.
* **Studied record:** `SampleRegistry.IsStudied(subjectId)` (a ScenarioModule, saved per game).
* Samples are not `IScienceDataContainer`s, deliberately: stock Collect All, EVA Take Data and science boxes can't separate the data from the ore.

## Known limits

* Sandbox: samples work but carry no science (there's no R&D).
* Asteroid sampling doesn't take mass off the asteroid.
* The drill doesn't generate heat while sampling.
* Comets aren't supported yet.

## License

TBD.
