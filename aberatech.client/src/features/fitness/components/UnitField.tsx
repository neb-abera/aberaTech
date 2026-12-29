import Button from "@mui/material/Button";
import InputAdornment from "@mui/material/InputAdornment";
import TextField, { type TextFieldProps } from "@mui/material/TextField";
import * as React from "react";
import {
  formatSeconds,
  kgToLb,
  kmPaceToMile,
  lbToKg,
  milePaceToKm,
  parseClock,
} from "../core/format";

/** One way to type a quantity. The value itself is always metric. */
interface Unit {
  /** The unit as the label shows it. */
  name: string;
  /** The unit as the switch shows it, after the number. */
  short: string;
  fromMetric: (value: number) => number;
  toMetric: (value: number) => number;
  digits: number;
}

const same = (value: number) => value;

/** Each quantity's metric unit first: the one every field opens in. */
const UNITS = {
  mass: [
    { name: "kg", short: "kg", fromMetric: same, toMetric: same, digits: 1 },
    {
      name: "lb",
      short: "lb",
      fromMetric: kgToLb,
      toMetric: lbToKg,
      digits: 1,
    },
  ],
  massRate: [
    {
      name: "kg a week",
      short: "kg",
      fromMetric: same,
      toMetric: same,
      digits: 2,
    },
    {
      name: "lb a week",
      short: "lb",
      fromMetric: kgToLb,
      toMetric: lbToKg,
      digits: 2,
    },
  ],
  distance: [
    { name: "km", short: "km", fromMetric: same, toMetric: same, digits: 1 },
    {
      name: "miles",
      short: "mi",
      fromMetric: (km) => km / 1.609344,
      toMetric: (mi) => mi * 1.609344,
      digits: 1,
    },
  ],
  altitude: [
    { name: "m", short: "m", fromMetric: same, toMetric: same, digits: 0 },
    {
      name: "ft",
      short: "ft",
      fromMetric: (m) => m / 0.3048,
      toMetric: (ft) => ft * 0.3048,
      digits: 0,
    },
  ],
  pace: [
    {
      name: "m:ss a km",
      short: "/km",
      fromMetric: same,
      toMetric: same,
      digits: 0,
    },
    {
      name: "m:ss a mile",
      short: "/mi",
      fromMetric: kmPaceToMile,
      toMetric: milePaceToKm,
      digits: 0,
    },
  ],
} satisfies Record<string, [Unit, Unit]>;

export type Quantity = keyof typeof UNITS;

function toText(quantity: Quantity, unit: Unit, value: number | null): string {
  if (value === null || !Number.isFinite(value)) return "";
  const shown = unit.fromMetric(value);
  return quantity === "pace"
    ? formatSeconds(shown)
    : String(Number(shown.toFixed(unit.digits)));
}

function toValue(quantity: Quantity, unit: Unit, text: string): number | null {
  if (text.trim() === "") return null;
  const typed = quantity === "pace" ? parseClock(text) : Number(text);
  return typed === null || !Number.isFinite(typed)
    ? Number.NaN
    : unit.toMetric(typed);
}

/**
 * A number box that opens in the metric unit and can switch to miles, pounds,
 * or feet. Neb, 2026-12-29: miles may be an option, but the default is metric.
 *
 * The value is metric whichever unit is typed: null when the box is empty and
 * NaN when the text is not a number. A value nobody edits keeps its full
 * precision, since only typing calls onChange.
 */
export default function UnitField({
  label,
  quantity,
  value,
  onChange,
  slotProps,
  ...field
}: {
  label: string;
  quantity: Quantity;
  value: number | null;
  onChange: (value: number | null) => void;
} & Omit<TextFieldProps, "label" | "value" | "onChange" | "select" | "type">) {
  const [metric, other] = UNITS[quantity];
  const [unit, setUnit] = React.useState<Unit>(metric);
  const [text, setText] = React.useState(() => toText(quantity, unit, value));

  // The text follows a value set from outside, such as a reset or a save.
  const [seen, setSeen] = React.useState(value);
  if (!Object.is(seen, value)) {
    setSeen(value);
    setText(toText(quantity, unit, value));
  }

  const type = (next: string) => {
    const parsed = toValue(quantity, unit, next);
    setText(next);
    setSeen(parsed);
    onChange(parsed);
  };

  const next = unit === metric ? other : metric;
  const switchUnit = () => {
    setUnit(next);
    if (value !== null && Number.isFinite(value)) {
      setText(toText(quantity, next, value));
    } else if (text.trim() !== "") {
      // Text that is not a number stays, so it can be corrected.
      const parsed = toValue(quantity, next, text);
      setSeen(parsed);
      if (!Object.is(parsed, value)) onChange(parsed);
    }
  };

  return (
    <TextField
      {...field}
      label={label ? `${label} (${unit.name})` : undefined}
      value={text}
      onChange={(event) => type(event.target.value)}
      slotProps={{
        ...slotProps,
        htmlInput: {
          // Leaves room for the switch, so the box is as wide as its neighbors.
          size: 15,
          inputMode: quantity === "pace" ? "text" : "decimal",
          ...slotProps?.htmlInput,
        },
        input: {
          endAdornment: (
            <InputAdornment position="end">
              <Button
                size="small"
                onClick={switchUnit}
                aria-label={`${label || "Value"}: type in ${next.name}`}
                sx={{ minWidth: 0, px: 0.75, whiteSpace: "nowrap" }}
              >
                {`${unit.short} ⇄`}
              </Button>
            </InputAdornment>
          ),
        },
      }}
    />
  );
}
