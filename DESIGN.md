---
name: Hermes
description: Live class questions, written in blue biro on squared paper and ticked off in red pen.
colors:
  paper: "#fbfbf7"
  grid: "#e7ecf3"
  panel: "#ffffff"
  panel-2: "#f4f6f9"
  rule: "#dbe3ec"
  rule-strong: "#b9c5d3"
  ink: "#16181c"
  graphite: "#33363b"
  muted: "#5d6470"
  biro: "#1e3fae"
  biro-hover: "#17328c"
  biro-soft: "#e9eefb"
  on-biro: "#ffffff"
  pen: "#c42a24"
  pen-hover: "#a3211c"
  pen-soft: "#fcecea"
  on-pen: "#ffffff"
  live: "#1a7445"
  live-soft: "#e5f3eb"
typography:
  display:
    fontFamily: "Figtree, system-ui, -apple-system, Segoe UI, Roboto, sans-serif"
    fontSize: "4.5rem"
    fontWeight: 800
    lineHeight: 1.02
    letterSpacing: "-0.025em"
  headline:
    fontFamily: "Figtree, system-ui, -apple-system, Segoe UI, Roboto, sans-serif"
    fontSize: "2.25rem"
    fontWeight: 700
    lineHeight: 1.25
    letterSpacing: "-0.025em"
  title:
    fontFamily: "Figtree, system-ui, -apple-system, Segoe UI, Roboto, sans-serif"
    fontSize: "1.25rem"
    fontWeight: 600
    lineHeight: 1.375
  body:
    fontFamily: "Figtree, system-ui, -apple-system, Segoe UI, Roboto, sans-serif"
    fontSize: "0.9375rem"
    fontWeight: 400
    lineHeight: 1.625
  label:
    fontFamily: "Figtree, system-ui, -apple-system, Segoe UI, Roboto, sans-serif"
    fontSize: "0.8125rem"
    fontWeight: 600
    lineHeight: 1.4
  figure:
    fontFamily: "Figtree, system-ui, -apple-system, Segoe UI, Roboto, sans-serif"
    fontSize: "1.875rem"
    fontWeight: 700
    lineHeight: 1.25
    letterSpacing: "0.08em"
    fontFeature: "tnum"
rounded:
  md: "6px"
  lg: "8px"
  xl: "12px"
  full: "9999px"
spacing:
  gutter-mobile: "16px"
  gutter: "24px"
  panel: "20px"
  panel-md: "24px"
  grid: "24px"
components:
  button-primary:
    backgroundColor: "{colors.biro}"
    textColor: "{colors.on-biro}"
    rounded: "{rounded.lg}"
    padding: "10px 16px"
    height: "44px"
  button-primary-hover:
    backgroundColor: "{colors.biro-hover}"
  button-secondary:
    backgroundColor: "{colors.panel}"
    textColor: "{colors.ink}"
    rounded: "{rounded.lg}"
    padding: "10px 16px"
    height: "44px"
  button-secondary-hover:
    textColor: "{colors.biro}"
  button-danger:
    backgroundColor: "{colors.pen}"
    textColor: "{colors.on-pen}"
    rounded: "{rounded.lg}"
    padding: "10px 16px"
    height: "44px"
  button-danger-hover:
    backgroundColor: "{colors.pen-hover}"
  button-ghost:
    backgroundColor: "transparent"
    textColor: "{colors.graphite}"
    rounded: "{rounded.lg}"
    padding: "10px 16px"
  button-ghost-hover:
    backgroundColor: "{colors.panel-2}"
    textColor: "{colors.ink}"
  button-disabled:
    backgroundColor: "{colors.panel-2}"
    textColor: "{colors.muted}"
    rounded: "{rounded.lg}"
  input:
    backgroundColor: "{colors.panel}"
    textColor: "{colors.ink}"
    rounded: "{rounded.lg}"
    padding: "10px 14px"
    height: "44px"
  panel:
    backgroundColor: "{colors.panel}"
    rounded: "{rounded.xl}"
    padding: "{spacing.panel}"
  badge-answered:
    backgroundColor: "{colors.pen-soft}"
    textColor: "{colors.pen}"
    rounded: "{rounded.md}"
    padding: "4px 8px"
  badge-live:
    backgroundColor: "{colors.live-soft}"
    textColor: "{colors.live}"
    rounded: "{rounded.md}"
    padding: "4px 8px"
  badge-tag:
    backgroundColor: "{colors.panel-2}"
    textColor: "{colors.graphite}"
    rounded: "{rounded.md}"
    padding: "4px 8px"
  room-code:
    backgroundColor: "{colors.panel}"
    textColor: "{colors.biro}"
    typography: "{typography.figure}"
    rounded: "{rounded.lg}"
    padding: "8px 16px"
---

# Design System: Hermes

## Overview

**Creative North Star: "The Class Notebook"**

Hermes is a squared-paper exercise book open on the teacher's desk. Students write their questions in blue biro; the teacher answers them aloud and ticks them off in red pen. Everything on screen is either paper, a hairline, blue ink, or that single red correction. The faint 24px grid belongs to the page itself, and the white panels laid on top of it are clean sheets with no grid.

Density is calm but direct. The teacher reads the top open question and its vote count in one glance mid-sentence, so counts are large, blue and tabular, question text is set as a title rather than as body copy, and nothing decorative competes with the list. Depth is almost flat: hairline borders do the separating, and shadows appear only under floating sheets (dialogs, auth cards, the landing demo).

The dark theme is the same notebook at night: an ink-navy ground that keeps the grid, panels one step lighter, and biro blue and pen red lifted so they still read as ink and correction.

**Key Characteristics:**
- One accent, biro blue, for every primary action, count, code, link, focus ring and selection.
- Red pen means "answered" or "destructive" and nothing else.
- Squared 24px grid on the page ground only; panels are plain white (or night-navy) sheets.
- One family, Figtree, with tabular figures for every count, code and date.
- Small radii: 8px controls, 12px panels. 1px blue-grey hairlines.
- A red-pen tick that draws itself when a question is answered.

## Colors

Paper, blue-grey hairlines, graphite text, one blue ink, and a red pen held back for corrections; a quiet green exists only to say a room is live.

### Primary
- **Biro Blue** (`biro`): the single ink accent. Primary buttons, vote counts, room codes, the wordmark, link and secondary-button hover text, the focus ring and the caret. Hover deepens to **Biro Pressed** (`biro-hover`). **Biro Wash** (`biro-soft`) is the text-selection colour, the student vote-button hover, and the "ready" badge ground. Text on a blue fill uses `on-biro`.

### Secondary
- **Correction Red** (`pen`): the teacher's red pen. Only the answered tick, the Answered badge, the landing headline underline, destructive buttons (End session, delete), required-field asterisks and error text. Hover deepens to `pen-hover`; `pen-soft` grounds the Answered badge and the warning button.

### Tertiary
- **Live Green** (`live`, ground `live-soft`): status only. The pulsing live dot, the Live badge and the active-room card border. Never a button or a link.

### Neutral
- **Exercise-Book Paper** (`paper`): the page ground, under the grid.
- **Grid Line** (`grid`): the 24px squared ruling on the page ground; never used for anything else.
- **Clean Sheet** (`panel`): panels, the top bar, inputs, secondary buttons.
- **Shaded Sheet** (`panel-2`): answered rows, table headers, ghost-button hover, disabled fills, quiet tags.
- **Hairline** (`rule`): 1px panel borders and row dividers.
- **Firm Hairline** (`rule-strong`): input and secondary-button borders, interactive card hover, scrollbar thumb.
- **Ink** (`ink`): headings, question text, labels.
- **Graphite** (`graphite`): default body text.
- **Pencil Grey** (`muted`): metadata, hints, answered text, placeholders.

Night values (the `.dark` class swaps the same variables): paper #0d1530, grid #17224a, panel #131d3c, panel-2 #192446, rule #26335f, rule-strong #384679, ink #f2f4fb, graphite #d6dcec, muted #a1abc8, biro #95adff, biro-hover #b0c1ff, biro-soft #1f2d5c, on-biro #0d1220, pen #ff6f66, pen-hover #ff8a82, pen-soft #36191a, on-pen #1a0908, live #4cc386, live-soft #13301f. In the night theme hover lightens rather than darkens, and text on blue or red fills turns dark.

### Named Rules
**The One Ink Rule.** Biro blue is the only accent. If a new element needs emphasis, it gets blue or it gets weight; it never gets a new hue.

**The Red Pen Rule.** Red marks an answered question, a destructive action, or an error (message, invalid field, required asterisk), nothing else. A red element that is none of these is a bug.

**The Slate Inverse.** The one dark-fill button (`slate`) uses ink on paper inverted, so it flips correctly in both themes; do not hard-code a dark hex.

## Typography

**Display Font:** Figtree (with system-ui, -apple-system, Segoe UI, Roboto, sans-serif)
**Body Font:** Figtree
**Label/Mono Font:** Figtree with tabular figures

**Character:** One friendly geometric sans across every role, carried by weight (400 to 800) rather than by a second family. Headings balance, paragraphs wrap pretty.

### Hierarchy
- **Display** (800, 48px / 60px / 72px by breakpoint, 1.02, tight tracking): landing headline only.
- **Headline** (700, 28px mobile / 36px desktop, 1.25, tight tracking): room title, page titles. Landing section heads use 30-36px at 800.
- **Title** (600, 18px mobile / 20px desktop, 1.375): question text on the teacher dashboard; students see it at 16-17px, 500. Card and modal titles use 18px, 700.
- **Body** (400, 15px, 1.625): descriptive copy; 14px for status lines and inline messages. Landing lede 18px.
- **Label** (600, 13px): form labels, author names, the "Classroom" caption beside the code, small buttons. 12px for hints, badges and vote-word captions.
- **Figure** (700, tabular): room code 30px with 0.08em tracking in blue; vote counts 28px (teacher) or 18px (student button); empty-state code 60-72px, 800. Codes in tables use 0.06em tracking.

### Named Rules
**The Tabular Rule.** Every count, room code, date and number that can change uses tabular figures (`font-variant-numeric: tabular-nums`) so columns and live counters never jitter.

**The No-Eyebrow Rule.** No uppercase kicker or eyebrow labels above headings. A heading stands on its own; context goes in a metadata line beneath it.

## Layout

Content sits in a single centred column, max 1152px (Tailwind `max-w-6xl`), with 16px side gutters on mobile and 24px from 640px up. The page ground carries the 24px squared grid on `body` only, so every panel interrupts the ruling like a sheet laid on the book.

The teacher dashboard stacks a room header (title and live status line left, room-code box right from 640px) above one list panel. Rows are divided by hairlines, not separated into cards. Each row is a fixed 56px vote column, the question body, and the action at the right; on mobile the action drops below the text, indented to the body column. Answered rows sink to the bottom and shade to `panel-2`.

Panel padding is 20px, 24px from 768px. Rows use 16px vertical and 16-24px horizontal padding. Vertical rhythm between page blocks is 24-40px; landing sections breathe at 64-96px. Touch targets are at least 44px (buttons md, inputs, icon buttons); small buttons are 36px.

Breakpoints are Tailwind's defaults: 640 (sm), 768 (md), 1024 (lg).

## Elevation & Depth

Flat by default. Hairlines (`rule`) separate panels from the ground and rows from each other; the shaded sheet (`panel-2`) marks a quieter state. Shadows are reserved for sheets that float above the page and are always soft, blue-black and negatively spread.

### Shadow Vocabulary
- **Dialog lift** (`box-shadow: 0 12px 32px -8px rgb(11 14 20 / 0.35)`): modals, over a `#0b0e14` scrim at 55%.
- **Showcase lift** (`box-shadow: 0 12px 32px -16px rgb(11 14 20 / 0.25)`): the interactive demo room on the landing page.
- **Form sheet** (`box-shadow: 0 8px 24px -12px rgb(11 14 20 / 0.18)`): the login and register cards.

### Named Rules
**The Hairline Rule.** In-flow panels, list rows, cards and the top bar never cast a shadow. If something sits in the page, a 1px hairline is enough.

## Shapes

Gently squared. Controls (buttons, inputs, the room-code box, the vote button, icon buttons) use an 8px radius; panels, cards, list containers and dialogs use 12px; badges and small chips 6px. Full circles only for status dots and the mascot avatar. Borders are always 1px, except the 2px ink rule over each landing "How it works" step. List panels clip their first and last rows to the 12px outer corners.

The signature mark is hand-drawn rather than geometric: the red-pen tick (a 48x36 stroked path, 3.5px, round caps) and the red underline stroke beneath the landing headline's last word.

## Components

### Buttons
Solid, compact, unfussy: semibold Figtree on an 8px corner, colour-only transitions at 150ms, and a 1px press-down on active.
- **Shape:** 8px radius. Sizes sm (13px, 36px tall), md (14px, 44px), lg (15px, 48px).
- **Primary:** biro fill, white text; hover to biro-hover.
- **Secondary:** clean-sheet fill, ink text, firm hairline; hover turns border and text blue.
- **Danger:** pen fill; hover to pen-hover. Only for End session and delete.
- **Warning:** pen-soft fill, red text, 40% red border; hover firms the border.
- **Slate:** ink fill on paper text, 90% opacity on hover.
- **Ghost:** transparent, graphite text; hover to panel-2 and ink.
- **Disabled:** panel-2 fill, muted text, hairline border, no press.
- **Focus:** the global 2px biro outline at 2px offset.

### Chips / Badges
- **Style:** 6px radius, 12px semibold, 4px 8px padding, tinted ground with full-strength text: Live (green, pulsing dot), Ready (biro-soft), Answered (pen-soft, small check), Ended (panel-2, muted), Tag (panel-2, graphite).
- **State:** an open question shows no badge. Its "Pending" status text is screen-reader only; only Answered is drawn.

### Cards / Containers
- **Corner Style:** 12px.
- **Background:** panel.
- **Shadow Strategy:** none in flow (see Elevation).
- **Border:** 1px rule; firm hairline on hover when interactive; live-green border plus a 25% green ring for the active room.
- **Internal Padding:** 20px, 24px from 768px.

### Inputs / Fields
- **Style:** panel fill, 1px firm hairline, 8px radius, 15px ink text, 10px 14px padding, 44px tall. Label above at 13px semibold ink; required asterisk in red.
- **Focus:** border turns biro with a 2px biro ring at 20%.
- **Error / Disabled:** error border and message in pen with a 30% red ring; disabled drops to 50% opacity.

### Navigation
- **Top bar:** full-width panel with a bottom hairline, min 64px tall; the lowercase "hermes" wordmark at 28px, 800, in biro on the left; theme toggle (44px square icon button, hairline border) and actions on the right. No nav tabs.

### Question Row (signature)
The ranked list row. A 56px vote column on the left: teacher sees a read-only 28px bold blue count over a 12px "votes" caption; students get a 56x64 vote button (firm hairline, blue count, up-chevron; voted state fills biro with a check). Question text in ink, author at 13px semibold graphite, optional "Anonymous to peers" chip for students. Answered rows shade to panel-2, mute their text and count, show the Answered badge, and carry the red-pen tick. The list re-orders with a 200ms ease-out transform.

### Red-Pen Tick (signature)
A hand-drawn stroke in pen red that draws itself over 420ms (`stroke-dashoffset` 48 to 0, `cubic-bezier(0.16, 1, 0.3, 1)`) when a question becomes answered. On the teacher dashboard at 1024px and up it sits in the left page margin outside the list panel, like a teacher's margin mark; everywhere else it sits at the right of the row, which reserves 80px of right padding for it. The same draw animates the red underline beneath "unanswered." in the landing headline. Reduced motion shows both fully drawn.

### Room Code
A hairline box (8px radius, panel fill) pairing a 13px muted "Classroom" caption with the 6-digit code at 30px bold blue, tabular, 0.08em tracking. The empty dashboard repeats the code at 60-72px, 800.

### Dialogs
12px panel sheet, max 512px wide, 24px padding, dialog-lift shadow over a 55% blue-black scrim; fades in over 200ms and out over 150ms. Title 18px bold ink; a 44px ghost close button.

### Motion
State transitions are colour-only at 150ms (buttons, inputs, cards) to 200ms (row shading, dialog fade-in). The ranked list moves at 200ms ease-out. The tick draws in 420ms. Live dots pulse. Under `prefers-reduced-motion` the tick is static, transitions collapse to 0.01ms and the pulse stops.

## Do's and Don'ts

### Do:
- **Do** use biro blue for every primary action, count, code, focus ring and selection, and nothing else for emphasis.
- **Do** keep the 24px squared grid on the page ground (`body`) only.
- **Do** set every count, code and date in tabular figures.
- **Do** use 8px radius for controls and 12px for panels, with 1px hairline borders.
- **Do** mark an answered question with the shaded row, the Answered badge and the red-pen tick: dashboard tick in the left margin at 1024px and up, right of the row otherwise.
- **Do** keep transitions between 150ms and 250ms, the list move at 200ms, and make all motion instant under reduced motion.
- **Do** keep the dark theme as the same notebook at night by swapping the CSS variables, never by adding new colours.

### Don't:
- **Don't** use red for anything but answered state, destructive actions and errors.
- **Don't** draw the grid inside panels, cards, dialogs or the top bar.
- **Don't** add eyebrow or kicker labels above headings.
- **Don't** show a "Pending" or "Open" badge; open is the normal state and its status text is screen-reader only.
- **Don't** add a second accent hue, gradients, or an indigo-on-slate dashboard look.
- **Don't** put shadows on in-flow panels or list rows; shadows are for floating sheets only.
- **Don't** use green for actions; it means "live" and nothing else.
