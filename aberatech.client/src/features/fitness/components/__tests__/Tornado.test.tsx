// @vitest-environment jsdom
import { cleanup, render } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import SiteTheme from "../../../../test/SiteTheme";
import Tornado from "../Tornado";

afterEach(cleanup);

describe("Tornado", () => {
  // A label with the unit twice lost its last letter at the drawing's edge on
  // an iPhone.
  it("gives each range its unit once, so the label fits beside the bars", () => {
    const view = render(
      <Tornado
        baselineSeconds={700}
        sensitivities={[
          {
            factor: "RaceMassKg",
            label: "race weight",
            value: 70,
            elasticity: 0.8,
            perUnitSeconds: 8,
            lowValue: 60,
            highValue: 100,
            lowSeconds: 700,
            highSeconds: 810,
            swing: 110,
          },
        ]}
      />,
      { wrapper: SiteTheme },
    );
    expect(view.getByText("60.0 \u2192 100.0 kg \u00b7 110s")).toBeTruthy();
  });
});
