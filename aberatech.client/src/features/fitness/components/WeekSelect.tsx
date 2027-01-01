import MenuItem from "@mui/material/MenuItem";
import TextField from "@mui/material/TextField";
import type { WeekOption } from "./doses";

/**
 * One dropdown for the week a projection starts from. It shows the option
 * the week matches, or "Your own week" once an hour has been edited.
 */
export default function WeekSelect({
  options,
  weeklyHours,
  strengthHours,
  onPick,
}: {
  options: WeekOption[];
  weeklyHours: number;
  strengthHours: number;
  onPick: (option: WeekOption) => void;
}) {
  const match = options.find(
    (o) =>
      o.weeklyHours === weeklyHours &&
      (o.strengthHours === null || o.strengthHours === strengthHours),
  );
  return (
    <TextField
      select
      size="small"
      label="Start from"
      value={match?.key ?? "own"}
      onChange={(event) => {
        const picked = options.find((o) => o.key === event.target.value);
        if (picked) onPick(picked);
      }}
      // The longest option is wider than a phone's card, so it takes a second line.
      sx={{
        minWidth: 260,
        "& .MuiInputBase-root": { height: "auto", minHeight: "2.25rem" },
        "& .MuiSelect-select": { whiteSpace: "normal" },
      }}
    >
      <MenuItem value="own" disabled>
        Your own week
      </MenuItem>
      {options.map((o) => (
        <MenuItem key={o.key} value={o.key}>
          {o.label}
        </MenuItem>
      ))}
    </TextField>
  );
}
