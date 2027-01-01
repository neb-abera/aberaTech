# aberaTech.Fitness

The athlete console behind `/fitness`: verified training data in,
sourced predictions out.

## What it does

- **Ingests** whatever these services hand out, as they hand it out. One route,
  `POST /api/fitness/import`, sniffs the bytes: Garmin's "Export Your Data"
  archive (walked for its activity summaries and the originals nested in a
  second zip), a single `.fit` decoded with Garmin's own SDK, the Connect
  website's activities CSV, or a Hevy export CSV, and the official Hevy REST API
  when a Hevy Pro API key is configured. Content decides. The file name is
  ignored. Every import is idempotent: records land keyed by `(source, external
  id)`, and the archive keys on Garmin's own activity id, so re-importing it (or
  a later archive that overlaps it) updates rather than duplicates. Two files
  describing one session reconcile: see below.
- **Reconciles** the two files Garmin offers. The export carries a real UTC
  clock. The Connect website's CSV carries a wall clock and no zone, and an
  athlete who has moved has no single zone that would fit their history. So the
  same run read from both is matched on what the session was (sport, duration
  to the second, distance to 25 m, within any real UTC offset) and becomes one
  row. The export wins: a CSV row it already covers is not stored, and one
  imported earlier is replaced. Without that, uploading both doubles the weekly
  volume chart, quietly and in the flattering direction.
- **Analyses**: monthly aerobic trend as HR-normalized pace (the field version
  of a monthly aerobic-threshold test), weekly training dose against the plan,
  estimated 1RM trends (Epley, Brzycki cross-check), and rule-based highlights
  that carry their evidence, regressions included.
- **Predicts**: a VDOT trajectory under a training week stated by intensity,
  with an 80% band around it, race-time checkpoints over whatever distances
  and horizons are asked for, and per-goal probabilities.
- **Prescribes**: name any distance, any time and any date, and get back the
  week it needs, hours by zone, or the constraint that makes it impossible.
- **Gates selection**: the published standards between the athlete and a
  Special Forces slot (the AFT combat standard, the SFAS day-one minimums,
  Evoke's Selection Prep entry test, a Guard company's SFRE prerequisites and
  the competitive row) as dated gates scored from the log. Runs come from the
  VDOT anchor, rucks from a timed twelve-mile at the load or else from the
  Pandolf load-carriage model through the run engine, calisthenics from the
  best recent bodyweight set in the strength log, strength from the Epley
  triple, and the fitness test from the tables the Army published. Every line
  says whether its number was measured or modeled, and every line that the
  log cannot score is listed rather than dropped.
- **Forecasts each goal from where he is**: a run from the VDOT
  trajectory, a lift from today's max (`StrengthProgression`: 40% ± 10 in
  the first year below the level competing lifters start at, 12% ± 6 from
  it), and bodyweight and body fat from the weight plan and the weigh-ins
  since it began (`WeightForecast`). No forecast is a
  straight line through past readings. Until 2026-11-24 three were: they
  gave a 14% chance of 74.8 kg three weeks into a cut, −1 push-ups, and a
  13:00 mile at AeT in 8 weeks. An event with no model gets no forecast.
  Each forecast carries its due date, the date the goal is reached, and
  its arithmetic line by line. The Weight row on the Training tab draws the
  same weight forecast (`WeightTrajectory`): the expected path with its
  range, the plan's rate, and the scale's rate so far.
- **Reads the running plan**: `GET /api/fitness/plan` reads the planned runs
  on the athlete's intervals.icu calendar, which also feeds his watch. A run
  is named "Easy 60 min (9 km)". Its description is a workout in
  intervals.icu's text format, one step to a line, with the treadmill speed
  in the step's name. The answer is cached for the owner. It needs
  `IntervalsIcu:ApiKey`, and without one it answers `configured: false`.
  A run dated today or later is answered at the VDOT and the incline on
  file: `PlanSpeeds` gives each step the speed, pace, and repetition time of
  its pace letter from `PlanTargets`, the function the pace table's rows
  come from. `StepNames` maps a step's name to its letter. A step whose name
  it does not know keeps the calendar's numbers and is marked `unknown`. A
  run before today keeps the calendar's text. So does a run the calendar
  has a recording paired with. `behind` counts the runs the
  calendar still holds at older numbers. It names one step that differs, as
  the calendar has it (`was`) and as the VDOT gives it (`gives`).
  `?today=yyyy-MM-dd` is the reader's day, taken when it is within 1 day of
  the server's UTC date. In
  Development with no key, `IntervalsIcu:Fake` serves a made-up calendar
  (`FakeIntervalsIcu`).
- **Writes the running plan's numbers**: `PlanCalendarWrite` sends each run
  dated today or later whose text differs back to the calendar, so the watch
  shows what the page prints. A run with a recording paired to it
  (`paired_activity_id`) is never written, and the page prints it from the
  calendar's text. `CalendarText` builds the text from
  `PlanSpeeds`. It changes the speed, the pace, and the repetition time of a
  step with a pace letter, the incline in the header, and the distance in the
  run's name. Minutes, repeats, strides, recovery jogs, and a step renamed
  by hand stay as written. A pass runs from `FitnessSyncWorker` when the VDOT
  or the incline on file changes, once after a start, and once every 24 h. It
  reads the athlete's time zone and the calendar in 1 request each and sends
  1 `PUT` for each run that differs. A profile with no measured VDOT is never written. The write runs
  in production. Any other copy writes only with
  `IntervalsIcu:WriteCalendar` set to `true`, and `false` turns it off in
  production. Today is the day in the time zone intervals.icu holds for the
  athlete, and in America/New_York when it names none. The plan's answer
  says whether this copy writes from the VDOT on file (`writes`) and gives
  the words of a failed pass (`writeFailed`).
- **Reads the pack**: a ruck's load is parsed from the activity name
  ("Ruck 45lb", "12 mi @ 20 kg") or typed per ruck on the page, kept in
  kilograms and shown in both units. Rucks are trended as pace at the
  reference heart rate and reference load, and a timed march reads back to
  the run VDOT it implies.
- **Scores the AFT**: five raw results in, points per event and the combat
  standard out, on the athlete's age band, from the 1 June 2025 tables
  transcribed row for row.
- **Cites**: every model carries a discipline-matched citation (Daniels,
  Banister/Busso, Seiler, San-Millán & Brooks, Johnston/Kuenzle/Paikowski,
  Cureton & Sparling, Rønnestad & Mujika, Gabbett, Coggan, Epley, Brzycki,
  Seber & Wild). `/api/fitness/citations` serves the registry. The UI renders
  it under Sources, and every number links to the step that produced it.

## The model

Everything below is computed, and every result the API returns
ships a trace of the arithmetic with this athlete's numbers substituted.

### Race equivalency

Daniels VDOT (Daniels & Gilbert 1979): a race time implies an oxygen-cost
score, and equal scores are equivalent performances. `Vdot.SpeedElasticity`
differentiates the same equations to get d(ln VDOT)/d(ln speed) at the
athlete's own pace (about 1.1), which is what turns a measured pace
improvement into a fitness one.

### What a training week buys

The dose is a vector of hours by intensity, and each zone saturates:

```
C(h) = 38 + r · Σ bᵢ·sᵢ·(1 − e^(−hᵢ/sᵢ))
```

| Zone      | bᵢ (VDOT per hour, first hour) | sᵢ (saturation, h/week) | strain per hour |
| --------- | ------------------------------ | ----------------------- | --------------- |
| Easy      | 1.960                          | 14.0                    | 1.0             |
| Threshold | 2.856                          | 1.2                     | 2.5             |
| Interval  | 3.373                          | 0.6                     | 4.5             |
| Strength  | 1.078                          | 1.5                     | 1.5             |

The `bᵢ` were fixed by two conditions, both asserted in `DoseResponseTests`:
the optimal split of an eight-hour week comes out at 80% easy (Seiler's
observed distribution, reproduced rather than assumed), and over 4–12 h/week
the surface agrees within ~1.5 VDOT with the linear `C = 38 + 1.6h` ceiling
this app previously used, which was calibrated against documented
aerobic-deficiency recoveries. Past that range it deliberately diverges: a
straight line has no ceiling, and extrapolating one is what let this
calculator once answer "45.8 hours a week" for a five-mile time no human has
run. `r` is the athlete's responsiveness, fitted from their own history.

### How the hours get split

Maximising `C(h)` subject to `Σhᵢ = H` and `Σcᵢhᵢ ≤ Sₘₐₓ` is a constrained
optimum, solved from the Lagrangian conditions rather than by search:

```
r·bᵢ·e^(−hᵢ/sᵢ) = λ + μ·cᵢ    ⟹    hᵢ = sᵢ·ln(r·bᵢ / (λ + μ·cᵢ))
```

so an inner bisection on λ meets the hours constraint and an outer one on μ
meets the recovery budget. λ is the shadow price of an hour (what one more
hour a week is worth in VDOT) and μ the price of recovery. Both are reported,
because "where should my next hour go" is answered by comparing them.

**Constrained by the state of the base.** Maximising the ceiling is the wrong
objective at low volume: with ninety minutes a week nothing is saturated, every
zone's first hour looks valuable, and the unconstrained optimum put only 43% of
the week into easy running. For an athlete whose aerobic threshold already lags
their lactate threshold by more than about 10% (the Uphill Athlete deficiency
test the app already computes), that is the opposite of the prescription, since
the deficit _is_ base. So intensity is capped at 10% of running hours for a
deficient athlete and 25% for a sound one, and the same 90-minute week comes
back 90% easy. The objective is constrained: the hard hours that
survive are split between threshold and interval exactly as the optimiser chose,
in the same ratio. An unrecorded lactate threshold takes the cautious cap. An
unmeasured base is not evidence of a sound one.

**Rucking counts at a discount.** It is the same engine through a different
movement: aerobic work that builds the same base, with a stride and economy that
do not fully transfer to running a race. An hour rucked counts as 0.75 of an
hour run towards the running ceiling. Hour-for-hour flattered a rucking week;
zero would be worse.

### The trajectory

An ODE rather than a formula, so a ramping plan is as computable as a steady
one:

```
dV/dt = k(V)·(C(h(t)) − V)
```

integrated by fourth-order Runge-Kutta at ~1.5-day steps. Under a constant dose
it reproduces the closed-form exponential to eight decimals, which is the test
that keeps the numerics honest. `k(V)` carries the retraining fast lane: 2.5×
the de-novo rate at the starting fitness, tapering to 1× at the age-adjusted
lifetime peak. Plans ramp at 8% a week from the week the athlete is training
(read out of their log, each session placed by its own average pace against
their own bands), so no date assumes a jump nobody could start.

### Bodyweight

VDOT is oxygen uptake _per kilogram_, so shedding fat mass leaves the engine's
absolute output alone while shrinking the denominator: VDOT scales with the
inverse of mass (Cureton & Sparling's added-load studies). Clamped to ±10% of
the starting mass, past which the fat-mass-only assumption has nothing behind
it, and symmetric: gaining mass costs exactly what losing it buys.

It applies to **both** ends of the trajectory, which it originally did not. The
anchor moves with race weight, and so does the reclaimable lifetime peak,
because that peak is a performance and the performance was run at a bodyweight.
Scaling only the anchor raised the starting fitness toward a ceiling that stayed
put, shortening the stretch re-earned at the retraining rate and making the
model gloomier the lighter the athlete planned to race. If the weight the peak
was set at is not recorded, the peak is left as run and the page says so rather
than guessing.

### Where a plan starts

A projection is of a plan, so the plan's starting conditions are stated. Three
inputs the athlete gives rather than the model guesses:

- **the week to start from**, if a build-up is being modeled at all.
- **the build-up rate**, which defaults to none: a plan is projected as
  written, trained in full from the first week.
- **whether the imported months count as evidence** about how this athlete
  responds to training.

The last one matters for a returning athlete more than anything else here. A
period of almost no training carries almost no information about dose-response,
and improvement during a return is detraining unwinding rather than a training
response. Fitting to it produces a confident-looking number about the wrong
thing. Left off, the rate and responsiveness come from the literature and the
starting fitness comes from the anchor race the athlete entered, which is the
honest position when the history is a record of not training.

The logged week is still read and still shown, as a suggestion beside the input
it might fill. It no longer reaches the projection on its own.

### How much the athlete can absorb

The recovery budget used to be a constant: every athlete was assumed to
tolerate what a full-time endurance athlete tolerates, so the model believed a
beginner could hold twenty hours a week as readily as someone eight years into
consistent base.

What grows with training age is the capacity to absorb load. Rather than model
that from a proxy, the athlete is asked for the quantity itself: **the biggest
week you have held for a month without breaking down**. That is answerable from
experience, and the budget is that week scored in the same strain units as
everything it is compared against, capped at a full-time athlete's.

It is a floor: a week already held is evidence the body absorbed it,
and a plan may still ramp beyond it. What it stops is a ceiling calculated from
volume nobody has reason to think this athlete could carry. The effect is large:
the maximum reachable ceiling is 49.9 for an athlete who has sustained four
hours a week, 60.0 at fourteen, and 64.4 when nothing is stated. An unstated
week keeps the previous behavior and says so in the assumptions.

### Losing it

Fitness falls as well as rises, and until recently this model could not say so:
the ceiling was floored at the athlete's starting fitness, so the gap driving
the trajectory was never negative and no dose, including none at all, made
anyone slower. A week that supports less than the athlete currently holds is
now a week they lose ground.

Losing is faster than gaining. Detraining is not training in reverse: Mujika and
Padilla put a trained athlete's VO2max loss at several per cent inside four
weeks, most of it rapidly reversible plasma volume and enzyme activity rather
than anything structural. The decay runs at seven times the de-novo approach
rate, which puts a month of nothing at about 8%, inside the range the
literature reports. The retraining fast lane applies only while fitness is
being regained. Speeding up a lay-off in proportion to how good the athlete
used to be would be backwards.

This is also what makes the shape of missed training matter. Compliance as a
single fraction cannot tell three good weeks and one lost one from 85% spread
evenly, and the two are not the same: on this model a plan with one month
missing lands materially behind the same total hours spread across the year, and
over half of what the gap costs is still there nine months later on identical
training since. A `DoseSchedule` can now carry a gap so that question can be
asked directly.

### Fitting it to the athlete

Three parameters (starting VDOT, approach rate `k`, responsiveness `r`) by
penalised nonlinear least squares (Levenberg-Marquardt, central-difference
Jacobian over the ODE solve). The penalty is a Gaussian prior on each
parameter at its literature value, so four noisy months cannot conclude the
athlete is twice as trainable as anyone alive. The priors wash out as the
history grows, and `dataWeight` reports which regime the answer is in.
Parameter covariance is `s²·(JᵀJ + Λ)⁻¹`.

### Uncertainty

The delta method pushes that covariance forward (`Var[V(t)] ≈ ∇θV·Σ·∇θV'`,
plus the residual spread) into the band on every projection and the
probability on every goal, `Φ((V(t) − target)/sd)`. A target with a 4% chance
is told it has a 4% chance.

### Whether a goal is possible at all

Checked in the order the constraints bind, each answered with the number that
decided it:

1. **Past the world record**: the target scores above the best performance on
   record, scored through the same equations.
2. **Past the age-graded record**: above that ceiling discounted to the
   athlete's age (flat to 34, then ~0.7%/year, the WMA shape).
3. **Past any trainable ceiling**: above `C(h)` at the largest week the
   athlete could sustain.
4. **Not by that date**: reachable later. The earliest date is quoted.
5. **More hours than you have**: reachable by the date, on hours the athlete
   has said they cannot give. The date on the hours they can is quoted.
6. **Reachable**: with the week it needs, zone by zone, and the odds.

### The posterior

The point fit above is the starting position for the real inference. A point
estimate with a delta-method normal is right when data are plentiful and the
likelihood is quadratic. For one athlete with a handful of noisy months, tightly
correlated parameters and hard bounds, it quietly reports symmetric intervals for
a skewed answer. So the model is sampled instead: adaptive Metropolis, four
chains, proposals shaped by the Cholesky factor of the chain's own covariance
(the parameters are correlated enough that a diagonal proposal is rejected 98% of
the time), with split-R̂ and effective sample size reported rather than assumed.

A fifth parameter joins the three above: the **scale error in pace-at-heart-rate
as a measure of fitness**. A treadmill that reads fast, a strap that reads high
and the imperfection of the normalisation itself all bias the proxy without
biasing a race, so that bias is estimated instead of assumed away. A synthetic
series read 4% fast is recovered at 0.957.

**What is and is not identified.** The parameters lie on a ridge: a proxy read
low, from a low start, approached slowly fits about as well as an accurate one
from a high start approached fast. The marginals therefore lean on their priors,
and presenting `k` as _measured_ would be dishonest. What survives the ridge is
the prediction: every combination on it fits the past and they agree closely
about the future, which is why the predictive intervals are calibrated where the
marginals are not. A time trial cuts across the ridge, because it observes
fitness without the proxy's scale: two of them take a thirty-month prediction
from 3.9 VDOT wide to 1.3.

Sampling takes ~2 s and is cached per version of the history, invalidated by
every import, sync and settings write.

### One solver, five factors

Weekly hours, compliance, race weight, strength hours and the date are all
factors, and each relationship is monotone, so one root-find answers every
direction: name a target, mark one factor as the unknown, and it is solved for,
once per posterior draw, so the answer is a distribution. Draws where nothing in
the bracket reaches the target are reported as having no answer rather than
clamped to the edge, and draws needing no change are counted separately, because
a median over a mixture of "needs nine hours" and "no change needed" means
nothing.

The derivatives come from the same evaluation. Elasticity (the percentage change
in race time per percentage change in a factor) is what makes an hour, a
kilogram and a compliance point comparable, and a two-factor sweep with the
target isoline traced through it answers what happens when both move.

### What to measure next

The model's limit is how thin the record is, so it prices the fix. For a
candidate measurement, the value it might return is drawn from the current
posterior predictive, the existing draws are reweighted by how well each
explains that value, and the spread of the prediction under those weights is the
expected result. Reweighting rather than re-sampling is what makes it cheap
enough to offer for every candidate at once.

### Checking it against reality

Every other number here is a claim about the future that nothing later checks.
The prediction ledger is the part that can say the model is wrong: a prediction
is written down with the plan it assumed and the interval it was quoted with,
and when its date arrives the page asks for the result.

The interval is the claim worth scoring, more than the median. A model whose
80% intervals contain the outcome about 80% of the time is working correctly;
one whose intervals almost always contain it is overcautious and not saying
much. The error is kept signed, because a model wrong in one direction is
biased while one wrong in both is merely imprecise, and averaging unsigned
errors hides which. An unscored prediction reports nothing rather than a zero
error, which would read as a perfect one and flatter every average taken over
the ledger.

The plan travels with the prediction because a miss is only attributable with
its assumptions attached: the difference between the model being wrong and the
plan not having happened.

## Configuration

Everything fails closed: with any of these missing, `/api/fitness/*` is never
mapped and `/api/fitness/me` answers `configured: false`.

| Setting                                      | Meaning                                                                                                                                                                                                  |
| -------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `ConnectionStrings:Fitness`                  | Postgres database (its own database on the shared server).                                                                                                                                               |
| `Fitness:AllowedEmails`                      | The Google accounts allowed in: the athlete.                                                                                                                                                             |
| `Admin:*` (existing)                         | Provides the Google sign-in schemes. Fitness reuses them.                                                                                                                                                |
| `Fitness:HevyApiKey`                         | Optional. Hevy Pro API key. Enables `/api/fitness/sync/hevy`. A container app secret. Keep it out of appsettings.                                                                                        |
| `Database:UseEntraAuth`                      | Same switch the scheduling database uses. Applies here too.                                                                                                                                              |
| `OneDrive:ClientId`, `OneDrive:ClientSecret` | Optional. The Entra app that reads the goals workbook from the athlete's OneDrive (personal accounts, delegated `Files.Read`). The secret is a container app secret. Without them the Goals tab says so. |
| `OneDrive:WorkbookPath`                      | The workbook's path from the drive's root. Defaults to `Documents/physical fitness/physical fitness goals.xlsx`.                                                                                         |
| `OneDrive:LocalWorkbookPath`                 | A workbook on disk read instead of OneDrive, for `make up` and the e2e suite. Never set in production.                                                                                                   |

## Withings and DXA scans

The Withings scale uploads over Wi-Fi to Withings. Withings' Public API and
its Apple Health sync both need a Withings+ subscription, $99.50 a year, for
an account made on or after 13 Oct 2026 ([API plans](https://developer.withings.com/developer-guide/v3/withings-solutions/withings-api-plans),
API Terms section 5.2). The owner's account was made on 16 Dec 2026. So the
dev box reads the owner's own data from app.withings.com, signed in in its
Chrome, with the getmeas call that web app makes, and posts Withings' answer
for the last 30 days to `POST /api/devbox/withings` with the heartbeat token.
`WithingsScaleImport` stores one weigh-in a day, the last step on the scale,
dated in the zone the Withings account names. A weight typed into the
account (attrib 2 or 4) is left out. The scale's body fat is stored as the
scale read it, marked `withings`. A second read of the same answer changes
no row.

A bioimpedance scale reads body fat off by an amount that differs per person.
A DXA scan logged on the Data tab measures that amount: DXA minus the scale's
reading on the scan morning, or within 2 days. `BodyFatCalibration` adds it to
every scale reading when `ReadinessEvidence` loads the weigh-ins. A body fat
typed on the weigh-in card takes no offset. The newest scan that pairs with a
scale weigh-in sets the offset.

A DXA body fat is logged as fat over total mass, the share the scale reports.
A GE Lunar report prints it as Region (%Fat) on the Total row. Its Tissue
(%Fat) leaves bone out. One scan reads 24.0% on the first and 25.1% on
the second.

## The dev box's reads

The box makes two reads for this site, each from a session only its Chrome
holds: the Withings scale, above, and Lose It's plan, below. `BoxReads` holds
their schedule.

### Lose It's weight plan and daily totals

Lose It has no API. Apple Health carries its weigh-ins and its food, and not
its plan, its budget, or its exercise. The dev box reads the plan from Lose It's data export in its own Chrome,
which holds the owner's Lose It sign-in, and posts two files to
`POST /api/devbox/loseit` with the heartbeat token: `profile.csv` (start
date and goal weight) and `daily-calorie-summary.csv`. The pounds a week is
the newest day whose budget sits a whole 250 kcal step under Lose It's
energy estimate. A budget held above the step, as at a measured resting
rate, is reported and does not set it. `LoseItPlanImport` writes the start
date, the rate, and the goal weight to the profile. Weigh-ins are not
read here, so each has one path.

The same file holds each day's food, exercise, and budget. Each day since the
plan's start date that has ended is stored in `LoseItDays`. The food diary
stays in Lose It.

The aberaTech app on the owner's iPhone sends each finished day's food from
Apple Health to `POST /api/app/health/calories` when Lose It logs some and at
least once a day (`HealthCalories`). A day the dev box has not read yet is
filled by `CalorieDays`:

| Figure   | Taken from                                                                                                                 |
| -------- | -------------------------------------------------------------------------------------------------------------------------- |
| Budget   | the newest day read from Lose It's export                                                                                  |
| Exercise | that day's workouts on intervals.icu, plus what Lose It counted beyond the workouts on an average of the last 14 read days |

The line's notes count the filled days. The box's next read replaces them.

`CalorieCheck` turns the last 7 days into the Calories line
on the Training tab and runs three checks:

| Check                     | It warns when                                                                         |
| ------------------------- | ------------------------------------------------------------------------------------- |
| The scale against the log | the measured rate of loss is over 2 standard errors outside the rate the log predicts |
| Enough food to train on   | food less exercise is 17.3 kcal per kg of fat-free mass a day or less (Jurov 2022)    |
| The budget                | food less exercise misses it by over 27% of the planned deficit                       |

A day under 800 kcal of food is left out and counted. A mean needs 3 logged
days. The fat-free mass comes from the newest DXA scan. The resting metabolic
rate is logged on the Data tab at `/api/fitness/resting-rates`.

### Once a day at most, once a week at least

The heartbeat reply orders each read when its last one is a day old, and does
not repeat the order for 4 hours, so the box reads at most once a day.
`BoxReadStarter` checks every hour and starts the parked box once either
read is 6 days old, and not again for 12 hours, so a read lands at
least once a week. A failed read is recorded on the Data tab. A new failure
reaches the owner's phone, except a lost sign-in, which the box renews itself
through Proton Pass or Google.

## Goals

The goals are the athlete's workbook, read at request time. `GET
/api/fitness/goals` downloads it through Microsoft Graph when its ETag has
changed, reads the essential rows (column B from the header that says
"Exercise" down to the "Non-essential metrics" line), and returns them in the
sheet's groups and order with the current value, its source, test points and
the forecast on 31 December of the year column F's header names. Graph's Excel
API does not serve personal OneDrive, so the file is parsed here with the Open
XML SDK. A row the catalog cannot measure is still shown, marked as not measured.

## Costs

Hosting rides the existing container app and Postgres server: no new
infrastructure. The only optional cost is Hevy Pro (~$24/year) for its API;
the CSV upload path keeps the free tier fully functional. Garmin's official
API is enterprise-only, so Garmin data arrives by export upload. By design,
no credentials for any third-party service are stored anywhere in this
feature.

## Reading an archive safely

An upload is a zip from outside, so `Ingest/Import.cs` treats it as hostile:
nothing is ever written to disk, so there is no path to traverse. Members are
read as streams and counted as they are read, because a zip's declared sizes
are written by whoever made it. The walk stops at 20,000 members, 64 MB for
any one of them, 512 MB across the whole archive, and two levels of nesting
(one more than Garmin itself uses). The request body is capped at 100 MB, which
is Kestrel's 30 MB default raised deliberately for this one route.
