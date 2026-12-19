import PageShell from "../components/PageShell";
import AsksPanel from "../features/asks/components/AsksPanel";

/**
 * What every Claude session needs the owner to do, in one list. The phone's
 * alert for a new ask opens this page.
 */
export default function Asks(props: { disableCustomTheme?: boolean }) {
  return (
    <PageShell {...props} maxWidth="md" title="Needs you">
      <AsksPanel />
    </PageShell>
  );
}
