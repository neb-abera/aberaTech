import heroAvatar276 from "../assets/headshot-276.webp";
import heroAvatarUrl from "../assets/headshot-336.webp";
import heroAvatar414 from "../assets/headshot-414.webp";
import { earlyRequestScript } from "./earlyRequest";
import {
  accountUrl,
  alertsStatusUrl,
  devBoxStatusUrl,
  documentUrl,
  fitnessMeUrl,
  linksDocumentKey,
  marksmanshipUrl,
  planDocumentKey,
  playbookTreeUrl,
  scheduleStateUrl,
  trainingPlanUrl,
} from "./firstRequests";
import { guides, primaryAction, projects } from "./sections";

/**
 * What each page says about itself to a browser tab, a search result and a
 * link preview.
 *
 * Every page used to ship under one title, "Built by Neb using .NET", with
 * no description and no preview card: a link to the cryptography guide pasted
 * into an email rendered as a blank card carrying a framework's name. The
 * prerender bakes these into each page's <head>, and App.tsx sets the title
 * on client-side navigation, both from this one list.
 */

export const siteName = "Neb Abera";
export const siteOrigin = "https://abera.tech";

/**
 * The one line under the name: the footer, the home page description, the
 * preview card and the Person record all say this and nothing more. Kept the
 * same on LinkedIn, so the two profiles agree.
 */
export const tagline =
  "Senior Computer Scientist at MITRE. Talk to me about secure embedded systems, cryptography, RF and signal processing, and systems engineering. I’m always open to book recommendations.";

/**
 * The picture the home page draws: the headshot at twice the avatar's largest
 * size. A hashed asset, unlike /headshot.jpg, which keeps its stable URL for
 * the Person record below. Named here because two things must agree on it:
 * the Hero that renders it and the preload that fetches it early.
 */
export const heroAvatar = {
  src: heroAvatarUrl,
  size: 336,
  // The avatar draws 138 px on a phone and 162 px wider, inside its 3 px
  // border. Each browser takes the file for its own pixel density: 276 at
  // two pixels a point, 414 at three. 336 alone gave a phone at 1.75 a file
  // with 7,503 of its 9,026 bytes to spare (Lighthouse, 2026-09-28).
  srcSet: `${heroAvatar276} 276w, ${heroAvatarUrl} 336w, ${heroAvatar414} 414w`,
  sizes: "(min-width: 600px) 162px, 138px",
  type: "image/webp",
} as const;

/**
 * The third-party hosts a page draws images from. Its head preconnects to
 * each, so the connection is open before the first image is requested. The
 * server's img-src names the same hosts. guides.test.tsx holds this list to
 * the images the page renders.
 */
export const pagePreconnects: Record<string, readonly string[]> = {
  "/transition": [
    "https://assets.recruitmilitary.com",
    "https://nvf.org",
    "https://www.hiringourheroes.org",
    "https://www.va.gov",
    "https://www.yceml.net",
  ],
};

/**
 * The API request a page makes as soon as it runs, started from its head
 * instead. /links sent it only after the bundle had loaded and rendered:
 * 810 ms into a warm load from Amman, with the answer at 920 to 1,750 ms.
 * earlyRequest.ts hands the head's answer to the page's own fetch, so it
 * is still one request. The addresses come from firstRequests.ts, which
 * imports nothing: this file is in the entry script, and an address
 * imported from a feature's client brought the whole client with it.
 */
export const pageRequests: Record<string, { url: string; zone?: boolean }> = {
  "/links": { url: documentUrl(linksDocumentKey) },
  "/plan": { url: documentUrl(planDocumentKey) },
  "/devbox": { url: devBoxStatusUrl },
  "/alerts": { url: alertsStatusUrl },
  "/fitness": { url: fitnessMeUrl },
  "/pace": { url: fitnessMeUrl },
  "/schedule/admin": { url: accountUrl },
  // Who is asking comes first on /planner: a visitor never asks for the plan.
  "/planner": { url: accountUrl },
  // A visitor never asks for the countdowns, so who is asking comes first.
  "/dates": { url: accountUrl },
  // The network is the owner's alone, so who is asking comes first.
  "/network": { url: accountUrl },
  "/playbook": { url: playbookTreeUrl },
  "/marksmanship": { url: marksmanshipUrl },
  "/training-plan": { url: trainingPlanUrl },
  // The schedule asks for its day in the viewer's zone.
  "/schedule": { url: scheduleStateUrl, zone: true },
};

export interface PageMeta {
  /** The <title>. The site name is appended to every page but the home page. */
  title: string;
  /** One or two sentences for search results and link previews. */
  description: string;
}

const structuralMeta: Record<string, PageMeta> = {
  "/": {
    title: siteName,
    description: tagline,
  },
  "/guides": {
    title: "Guides",
    description:
      "Guides I wrote and work from: leaving the Army, learning to program, field radio, signal processing, and post-quantum cryptography.",
  },
  "/projects": {
    title: "Projects",
    description:
      "Tools I built and run: a graduate course planner that solves prerequisites and degree rules, a date calculator with countdowns, and a social app for dog owners.",
  },
  [primaryAction.to]: {
    title: primaryAction.title,
    description: primaryAction.blurb,
  },
  "/schedule/admin": {
    title: "Queue",
    description: "The scheduling queue, for its owner.",
  },
  "/fitness": {
    title: "Military athlete console",
    description: "The owner's fitness console: goals, plan, and training log.",
  },
  "/links": {
    title: "Bookmarks",
    description: "The owner's bookmarks.",
  },
  "/plan": {
    title: "Career plan",
    description: "The owner's plan, kept on the server.",
  },
  "/alerts": {
    title: "Calendar alerts",
    description: "The owner's calendar alerts: mute, skip and a test send.",
  },
  "/devbox": {
    title: "Dev box",
    description:
      "The owner's dev box: its state, a button that starts it, and the terminal and desktop in a browser tab.",
  },
  "/network": {
    title: "Network",
    description: "The owner's network, drawn by sector.",
  },
  "/playbook": {
    title: "Leadership playbook",
    description: "The owner's Notion playbook, read live.",
  },
  "/marksmanship": {
    title: "Marksmanship",
    description:
      "The owner's President's Hundred plan and training log, read live.",
  },
  "/pace": {
    title: "Pace scale",
    description: "The owner's pace scale: min/km and km/h beside min/mile.",
  },
  "/training-plan": {
    title: "Evoke plan",
    description: "The owner's fitness plan, read live from Notion.",
  },
  "/training": {
    title: "Math and programming",
    description:
      "A path in competitive math and programming, from the basics to olympiad level: the order, the sources, and the record.",
  },
  "/math-degree": {
    title: "Math degree",
    description:
      "A self-study mathematics degree in UMD's course order: the books, the lectures, the problem sets, and the record.",
  },
};

const entryMeta = Object.fromEntries(
  [...guides, ...projects]
    .filter((entry) => !entry.external)
    .map((entry) => [
      entry.to,
      { title: entry.title, description: entry.blurb },
    ]),
);

/** Every route the app serves, with its title and description. */
export const meta: Record<string, PageMeta> = {
  ...entryMeta,
  ...structuralMeta,
};

/** For a page the app does not have. */
export const notFoundMeta: PageMeta = {
  title: "No page at that address",
  description: "Nothing lives at that address.",
};

/** The tab title for a route, or for a route the app does not have. */
export function titleFor(route: string): string {
  const page = meta[route] ?? notFoundMeta;
  return page.title === siteName ? siteName : `${page.title} · ${siteName}`;
}

const escapeHtml = (value: string): string =>
  value
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;");

/**
 * The structured description of the person behind the site, for search
 * engines. Only the home page carries it: it is about the author, not the
 * page, and one copy is enough. It says what the footer already says.
 */
const person = {
  "@context": "https://schema.org",
  "@type": "Person",
  name: "Neb Abera",
  url: siteOrigin,
  image: `${siteOrigin}/headshot.jpg`,
  jobTitle: "Senior Computer Scientist",
  worksFor: { "@type": "Organization", name: "MITRE" },
  sameAs: [
    "https://www.linkedin.com/in/neb-abera/",
    "https://github.com/neb-abera",
    "https://www.goodreads.com/user/show/195486486-neb",
  ],
};

/** The home page is about a person, a guide is an article, a tool is a site. */
function ogType(route: string): "profile" | "article" | "website" {
  if (route === "/") return "profile";
  return guides.some((entry) => entry.to === route) ? "article" : "website";
}

/**
 * The <head> markup for one route, prerendered or not: title, description, canonical
 * URL, and the Open Graph and Twitter tags that turn a pasted link into a
 * card. The JSON-LD script is data, not code: browsers never execute it, so
 * the content security policy's script hashes do not apply to it.
 */
export function headFor(route: string): string {
  const page = meta[route] ?? notFoundMeta;
  const title = escapeHtml(titleFor(route));
  const description = escapeHtml(page.description);
  const url = escapeHtml(siteOrigin + (route === "/" ? "/" : route));
  const image = `${siteOrigin}/og.png`;
  const lines = [
    `<title>${title}</title>`,
    `<meta name="description" content="${description}" />`,
    `<link rel="canonical" href="${url}" />`,
    `<meta property="og:type" content="${ogType(route)}" />`,
    `<meta property="og:site_name" content="${siteName}" />`,
    `<meta property="og:title" content="${title}" />`,
    `<meta property="og:description" content="${description}" />`,
    `<meta property="og:url" content="${url}" />`,
    `<meta property="og:image" content="${image}" />`,
    `<meta property="og:image:width" content="1200" />`,
    `<meta property="og:image:height" content="630" />`,
    `<meta name="twitter:card" content="summary_large_image" />`,
    `<meta name="twitter:title" content="${title}" />`,
    `<meta name="twitter:description" content="${description}" />`,
    `<meta name="twitter:image" content="${image}" />`,
  ];
  for (const origin of pagePreconnects[route] ?? []) {
    lines.push(`<link rel="preconnect" href="${origin}" />`);
  }
  const request = pageRequests[route];
  if (request !== undefined) {
    lines.push(
      `<script>${earlyRequestScript(request.url, { zone: request.zone })}</script>`,
    );
  }
  if (route === "/") {
    // The avatar is the largest thing in the home page's first screen. React
    // emits a preload of its own for a high-priority image, but at the top of
    // the body; this one is in the head, ahead of the scripts, and names the
    // type so a browser without WebP does not fetch what it cannot draw. It
    // carries the same srcset and sizes as the image, so the browser
    // preloads the file it then draws: both read heroAvatar. The prerender
    // drops React's copy (imagePreloads.ts), so the page holds one.
    lines.push(
      `<link rel="preload" as="image" href="${escapeHtml(heroAvatar.src)}" imagesrcset="${escapeHtml(heroAvatar.srcSet)}" imagesizes="${escapeHtml(heroAvatar.sizes)}" type="${heroAvatar.type}" fetchpriority="high" />`,
    );
    lines.push(
      `<script type="application/ld+json">${JSON.stringify(person)}</script>`,
    );
  }
  return lines.join("\n    ");
}
