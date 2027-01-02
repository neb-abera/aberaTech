import Button from "@mui/material/Button";

/**
 * Takes one row out of a list. The button says Remove, and `row` names the
 * row for a screen reader: "Remove the scan of 2030-01-31".
 */
export default function RemoveButton({
  row,
  onClick,
}: {
  row: string;
  onClick: () => void;
}) {
  return (
    <Button
      size="small"
      aria-label={`Remove ${row}`}
      onClick={onClick}
      sx={{ flexShrink: 0, minWidth: 0 }}
    >
      Remove
    </Button>
  );
}
