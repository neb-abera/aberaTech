import Alert from "@mui/material/Alert";
import Button from "@mui/material/Button";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import Divider from "@mui/material/Divider";
import MenuItem from "@mui/material/MenuItem";
import Stack from "@mui/material/Stack";
import TextField from "@mui/material/TextField";
import * as React from "react";
import Typography from "../../../components/Words";
import {
  type SettingsDto,
  type SettingsUpdate,
  saveSettings,
} from "../core/api";
import { formatSeconds } from "../core/format";

import { MILE, parseRaceTime, RACE_DISTANCES } from "./raceDistances";
import UnitField from "./UnitField";

type Status = { ok: boolean; text: string } | null;

/** The body weights the server accepts, in kilograms, or none at all. */
function weightAllowed(kg: number | null): boolean {
  return kg === null || (kg >= 30 && kg <= 250);
}

/** One part of the profile: its own fields, its own Save, its own result. */
function Part({
  title,
  help,
  status,
  onSave,
  saveLabel = "Save",
  children,
}: {
  title: string;
  help: string;
  status: Status;
  onSave: () => void;
  saveLabel?: string;
  children: React.ReactNode;
}) {
  return (
    <Stack spacing={1.5} component="section" aria-label={title}>
      <div>
        <Typography variant="subtitle1" component="h3">
          {title}
        </Typography>
        <Typography variant="body2" sx={{ color: "text.secondary" }}>
          {help}
        </Typography>
      </div>
      <Stack
        direction={{ xs: "column", sm: "row" }}
        spacing={2}
        useFlexGap
        // A column that wraps grows to its longest option, past the card.
        sx={{
          alignItems: { sm: "flex-start" },
          flexWrap: { sm: "wrap" },
          rowGap: 2,
          "& > *": { maxWidth: "100%" },
          // The theme's flex box turns off the select's own ellipsis, and a
          // long option runs under the arrow.
          "&&& .MuiSelect-select": { display: "block" },
        }}
      >
        {children}
        <Button
          variant="outlined"
          onClick={onSave}
          sx={{ alignSelf: "center" }}
        >
          {saveLabel}
        </Button>
      </Stack>
      {status && (
        <Alert severity={status.ok ? "success" : "error"}>{status.text}</Alert>
      )}
    </Stack>
  );
}

/**
 * The athlete's history and context, in parts that save on their own.
 * Until 2026-11-04 one Save sent every field, so changing the hours appeared
 * to re-submit the anchor race with it (Neb). Since 2026-11-13 races are kept
 * on the Races and time trials card, and altitude on the place log.
 */
export default function ProfileCard({
  settings,
  onSaved,
}: {
  settings: SettingsDto;
  onSaved: () => void;
}) {
  // Training history. The hours a week to train are set on the Goals tab,
  // beside the forecasts that use them.
  const [sustainedHours, setSustainedHours] = React.useState(
    settings.sustainedWeeklyHours === null
      ? ""
      : String(settings.sustainedWeeklyHours),
  );
  const [hoursStatus, setHoursStatus] = React.useState<Status>(null);

  // Lifetime best.
  const [peakDistance, setPeakDistance] = React.useState(
    settings.pastPeakDistanceMeters ?? 2 * MILE,
  );
  const [peakTime, setPeakTime] = React.useState(
    settings.pastPeakSeconds === null
      ? ""
      : formatSeconds(settings.pastPeakSeconds),
  );
  const [peakYear, setPeakYear] = React.useState(
    settings.pastPeakYear === null ? "" : String(settings.pastPeakYear),
  );
  const [peakWeightKg, setPeakWeightKg] = React.useState(
    settings.pastPeakWeightKg,
  );
  const [peakStatus, setPeakStatus] = React.useState<Status>(null);

  // About you.
  const [book, setBook] = React.useState(
    settings.female === null ? "unstated" : settings.female ? "women" : "men",
  );
  const [birthYear, setBirthYear] = React.useState(
    settings.birthYear === null ? "" : String(settings.birthYear),
  );
  const [goalWeightKg, setGoalWeightKg] = React.useState(settings.goalWeightKg);
  const [aboutStatus, setAboutStatus] = React.useState<Status>(null);
  const [weightStatus, setWeightStatus] = React.useState<Status>(null);

  // Height. The fat-free mass index on the Goals tab divides by it.
  const [heightCm, setHeightCm] = React.useState(
    settings.heightCm == null ? "" : String(settings.heightCm),
  );
  const [heightStatus, setHeightStatus] = React.useState<Status>(null);

  const send = async (
    changes: Partial<SettingsUpdate>,
    said: string,
    set: (s: Status) => void,
  ) => {
    try {
      await saveSettings(changes);
      set({ ok: true, text: said });
      onSaved();
    } catch {
      set({ ok: false, text: "Could not save. Nothing changed." });
    }
  };

  const saveHours = () => {
    const sustained = Number(sustainedHours);
    if (
      sustainedHours.trim() !== "" &&
      (!Number.isFinite(sustained) || sustained < 0 || sustained > 40)
    ) {
      setHoursStatus({ ok: false, text: "Biggest week must be 0-40 hours." });
      return;
    }
    void send(
      { sustainedWeeklyHours: sustainedHours.trim() === "" ? null : sustained },
      "Saved the biggest week. Nothing else changed.",
      setHoursStatus,
    );
  };

  const savePeak = () => {
    const seconds = peakTime.trim() === "" ? null : parseRaceTime(peakTime);
    if (peakTime.trim() !== "" && seconds === null) {
      setPeakStatus({ ok: false, text: "Time must look like 12:45." });
      return;
    }
    if (!weightAllowed(peakWeightKg)) {
      setPeakStatus({ ok: false, text: "Weight then must be 30-250 kg." });
      return;
    }
    void send(
      {
        pastPeakDistanceMeters: seconds === null ? null : peakDistance,
        pastPeakSeconds: seconds,
        pastPeakYear: peakYear.trim() === "" ? null : Number(peakYear),
        pastPeakWeightKg: peakWeightKg,
      },
      "Saved the lifetime best. Nothing else changed.",
      setPeakStatus,
    );
  };

  const saveAbout = () => {
    void send(
      {
        female: book === "unstated" ? null : book === "women",
        birthYear: birthYear.trim() === "" ? null : Number(birthYear),
      },
      "Saved. Nothing else changed.",
      setAboutStatus,
    );
  };

  // The goal weight saves alone. Until 2026-12-17 it shared About you's
  // Save, so setting it sent the record book and birth year again (Neb).
  const saveWeight = () => {
    if (!weightAllowed(goalWeightKg)) {
      setWeightStatus({
        ok: false,
        text: "Goal weight must be 30-250 kg.",
      });
      return;
    }
    void send(
      { goalWeightKg },
      "Saved the goal weight. Nothing else changed.",
      setWeightStatus,
    );
  };

  // The height saves alone, like every other part.
  const saveHeight = () => {
    const height = Number(heightCm);
    if (
      heightCm.trim() !== "" &&
      (!Number.isFinite(height) || height < 100 || height > 230)
    ) {
      setHeightStatus({ ok: false, text: "Height must be 100-230 cm." });
      return;
    }
    void send(
      { heightCm: heightCm.trim() === "" ? null : height },
      "Saved the height. Nothing else changed.",
      setHeightStatus,
    );
  };

  return (
    <Card variant="outlined">
      <CardContent>
        <Typography variant="h6" sx={{ mb: 0.5 }}>
          Athlete profile
        </Typography>
        <Typography variant="body2" sx={{ color: "text.secondary", mb: 2 }}>
          Each Save sends only its own part.
        </Typography>

        <Stack spacing={2.5} divider={<Divider flexItem />}>
          <Part
            title="Training history"
            help="The hours a week to train are set on the Goals tab, beside its forecasts."
            status={hoursStatus}
            onSave={saveHours}
          >
            <TextField
              label="Biggest week you have held (h)"
              type="number"
              value={sustainedHours}
              onChange={(event) => setSustainedHours(event.target.value)}
              helperText="Held for a month without breaking down"
              slotProps={{ htmlInput: { min: 0, max: 40, step: 0.5 } }}
              sx={{ width: 260 }}
            />
          </Part>

          <Part
            title="Lifetime best"
            help="Fitness you have held before comes back faster, so this moves every date."
            status={peakStatus}
            onSave={savePeak}
          >
            <TextField
              select
              label="Distance"
              value={peakDistance}
              onChange={(event) => setPeakDistance(Number(event.target.value))}
              sx={{ minWidth: 140 }}
            >
              {RACE_DISTANCES.map((d) => (
                <MenuItem key={d.label} value={d.meters}>
                  {d.label}
                </MenuItem>
              ))}
            </TextField>
            <TextField
              label="Time (m:ss)"
              value={peakTime}
              onChange={(event) => setPeakTime(event.target.value)}
              sx={{ width: 160 }}
            />
            <TextField
              label="Year it was run"
              value={peakYear}
              onChange={(event) => setPeakYear(event.target.value)}
              sx={{ width: 140 }}
            />
            <UnitField
              label="Weight then"
              quantity="mass"
              value={peakWeightKg}
              onChange={setPeakWeightKg}
              sx={{ width: 180 }}
            />
          </Part>

          <Part
            title="About you"
            help="Age and record book. Altitude is set by the place log."
            status={aboutStatus}
            onSave={saveAbout}
          >
            <TextField
              select
              label="Grade targets against"
              value={book}
              onChange={(event) => setBook(event.target.value)}
              sx={{ minWidth: { sm: 220 } }}
            >
              <MenuItem value="unstated">
                Unstated (open men's, most permissive)
              </MenuItem>
              <MenuItem value="men">Men's record book</MenuItem>
              <MenuItem value="women">Women's record book</MenuItem>
            </TextField>
            <TextField
              label="Birth year"
              value={birthYear}
              onChange={(event) => setBirthYear(event.target.value)}
              sx={{ width: 140 }}
            />
          </Part>

          <Part
            title="Goal weight"
            help="The weight the projection opens at and the weight plan stops at. The Goals tab sets it too."
            status={weightStatus}
            onSave={saveWeight}
          >
            <UnitField
              label="Goal weight"
              quantity="mass"
              value={goalWeightKg}
              onChange={setGoalWeightKg}
              sx={{ width: 190 }}
            />
          </Part>

          <Part
            title="Height"
            help="The Goals tab works your fat-free mass index from it, beside the male athletes'."
            status={heightStatus}
            onSave={saveHeight}
          >
            <TextField
              label="Height (cm)"
              value={heightCm}
              onChange={(event) => setHeightCm(event.target.value)}
              slotProps={{ htmlInput: { inputMode: "decimal" } }}
              sx={{ width: 140 }}
            />
          </Part>
        </Stack>
      </CardContent>
    </Card>
  );
}
