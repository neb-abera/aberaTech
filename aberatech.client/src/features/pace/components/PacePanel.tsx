import Alert from "@mui/material/Alert";
import Box from "@mui/material/Box";
import CircularProgress from "@mui/material/CircularProgress";
import Stack from "@mui/material/Stack";
import Typography from "@mui/material/Typography";
import * as React from "react";
import {
  ApiError,
  type FitnessMe,
  fetchMe,
  fetchSummary,
  type Summary,
} from "../../fitness/core/api";
import SignInToSee from "../../progress/components/SignInToSee";
import { ownMarks } from "../core/scale";
import PaceScale from "./PaceScale";

/**
 * The pace scale with the owner's marks, read from the fitness console's
 * data when the page opens. A visitor gets a sign-in button, and the
 * console is never asked.
 */
export default function PacePanel() {
  const [me, setMe] = React.useState<FitnessMe | null>(null);
  const [summary, setSummary] = React.useState<Summary | null>(null);
  const [failed, setFailed] = React.useState(false);

  React.useEffect(() => {
    let live = true;
    fetchMe()
      .then((state) => {
        if (!live) return;
        setMe(state);
        if (!state.signedIn) return;
        fetchSummary()
          .then((next) => live && setSummary(next))
          .catch((error: unknown) => {
            if (!live) return;
            if (error instanceof ApiError && error.needsSignIn)
              setMe({ ...state, signedIn: false });
            else setFailed(true);
          });
      })
      .catch(() => live && setFailed(true));
    return () => {
      live = false;
    };
  }, []);

  if (failed)
    return (
      <Alert severity="error">
        The fitness service did not answer. Try a reload.
      </Alert>
    );
  if (me === null) return <CircularProgress size={28} aria-label="Loading" />;
  if (!me.configured)
    return (
      <Alert severity="info">
        Fitness tracking is not set up on this deployment yet.
      </Alert>
    );
  if (!me.signedIn)
    return (
      <SignInToSee
        message="Training data is personal. Sign in to see it."
        returnUrl="/pace"
      />
    );
  if (summary === null)
    return <CircularProgress size={28} aria-label="Loading data" />;

  const own = ownMarks({
    fieldTests: summary.fieldTests,
    efforts: summary.efforts ?? [],
    trainingPaces: summary.trainingPaces,
  });

  return (
    <Stack spacing={2}>
      {/* A phone scrolls the scale sideways. The box takes focus so the
          keyboard can scroll it too. */}
      <Box
        sx={{ overflowX: "auto" }}
        tabIndex={0}
        role="region"
        aria-label="Pace scale. Scrolls sideways on a narrow screen."
      >
        <Box sx={{ minWidth: 660 }}>
          <PaceScale own={own} />
        </Box>
      </Box>
      <Typography variant="body2" sx={{ fontWeight: 700 }}>
        min/km = 60 ÷ km/h. min/mile = min/km × 1.61. 400 m lap = min/km × 0.4.
      </Typography>
      <Typography variant="body2" color="text.secondary">
        Faster is higher. Bold paces are the anchors to memorize. The gray band
        is a typical gym treadmill’s top speed, 20 to 25 km/h. My marks come
        from the fitness console: the newest aerobic threshold test, the three
        newest races or AFT 2-miles, and the training paces it sets from them.
        Records are men’s, as of 2026.
      </Typography>
    </Stack>
  );
}
