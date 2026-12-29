import Box from "@mui/material/Box";
import Button from "@mui/material/Button";
import Card from "@mui/material/Card";
import CardContent from "@mui/material/CardContent";
import Stack from "@mui/material/Stack";
import Typography from "@mui/material/Typography";
import * as React from "react";
import type { Highlight, Summary } from "../core/api";

/**
 * The bottom line, then each finding behind it with its numbers. The server
 * orders the findings, and Copy takes the same page as text.
 */
export default function TakeawaysCard({ summary }: { summary: Summary }) {
  const [copied, setCopied] = React.useState(false);
  // biome-ignore lint/correctness/useExhaustiveDependencies: a new summary is a new reading.
  const readAt = React.useMemo(() => new Date(), [summary]);
  const { digest, highlights } = summary;

  const copy = async () => {
    if (!digest) return;
    try {
      await navigator.clipboard.writeText(digest.text);
      setCopied(true);
      window.setTimeout(() => setCopied(false), 2000);
    } catch {
      setCopied(false);
    }
  };

  return (
    <Card variant="outlined">
      <CardContent>
        {digest && (
          <Typography variant="h6" component="p" sx={{ lineHeight: 1.35 }}>
            {digest.bottomLine}
          </Typography>
        )}
        <Stack
          direction="row"
          spacing={1}
          sx={{ alignItems: "center", flexWrap: "wrap" }}
        >
          <Typography variant="caption" sx={{ color: "text.secondary" }}>
            Data read{" "}
            {readAt.toLocaleDateString("en-US", {
              weekday: "long",
              month: "long",
              day: "numeric",
            })}
          </Typography>
          {digest && (
            <Button size="small" onClick={() => void copy()}>
              {copied ? "Copied" : "Copy as text"}
            </Button>
          )}
        </Stack>
        <Findings
          title="Act on"
          color="warning.main"
          findings={highlights.filter((h) => !h.positive)}
        />
        <Findings
          title="Going well"
          color="success.main"
          findings={highlights.filter((h) => h.positive)}
        />
      </CardContent>
    </Card>
  );
}

function Findings({
  title,
  color,
  findings,
}: {
  title: string;
  color: string;
  findings: Highlight[];
}) {
  const id = React.useId();
  if (findings.length === 0) return null;
  return (
    <Box sx={{ mt: 2 }}>
      <Typography
        id={id}
        variant="subtitle2"
        component="h3"
        sx={{ mb: 0.5 }}
      >
        {title}
      </Typography>
      <Box
        component="ul"
        aria-labelledby={id}
        sx={{
          m: 0,
          pl: 2,
          borderLeft: 3,
          borderColor: color,
          listStyle: "none",
        }}
      >
        {findings.map((finding) => (
          <Box
            component="li"
            key={finding.kind + finding.headline}
            sx={{ "& + &": { mt: 1.25 } }}
          >
            <Typography sx={{ fontWeight: 600 }}>{finding.headline}</Typography>
            <Typography variant="body2" sx={{ color: "text.secondary" }}>
              {finding.evidence}
            </Typography>
          </Box>
        ))}
      </Box>
    </Box>
  );
}
