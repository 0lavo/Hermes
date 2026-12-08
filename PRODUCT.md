# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

## Users

- **Teacher (room owner).** Creates a room, starts a session and keeps the live dashboard open on their own laptop screen while teaching. The dashboard is read at a glance, mid-sentence, without stopping the class: they look, see what the class is stuck on, and carry on.
- **Student (participant).** Joins with a 6-digit code, chooses to appear by name or anonymously, posts questions and upvotes classmates' questions. Students use a phone or a laptop in roughly equal measure.
- Roles are per room, not per account: the same person can own one room and join another.

## Product Purpose

Hermes surfaces the class's doubts in real time so the teacher gets continuous feedback without interrupting the lesson. Success: the most-voted open question is obvious within a second of looking at the dashboard, and students ask instead of staying silent.

## Positioning

Questions are ranked by classmates' votes and pushed live (SignalR), and every student can choose anonymity per question at the moment they ask, so shy students surface real blockers and the teacher sees what matters most to the whole room, not who spoke loudest.

## Operating Context

- University classroom (ISLA Gaia, Laboratório de Programação project, 2026/2027).
- Lifecycle: create room → start session (code becomes valid) → students join and ask/vote → teacher marks questions answered → teacher ends the session; a room can be reopened later as a new session.
- Questions with zero votes left are removed; answered questions stay visible but are settled.
- Real-time updates arrive over SignalR; the client reconnects and resynchronises after network drops.

## Capabilities and Constraints

- Stack: Vue 3 + TypeScript + Vite, Pinia, Vue Router, Tailwind CSS 4; backend .NET 10 REST + SignalR.
- Room codes are 6 digits (100000–999999), typed on phones with a numeric keypad.
- Question text max 500 characters.
- Light and dark themes both exist and must keep working (user toggle, persisted).
- Not built yet (do not present as working): room history, archive, restore, delete.
- UI copy is currently mixed: auth and join flows in Portuguese (PT-PT), landing, rooms and dashboard in English. Undecided which language the product ships in.

## Brand Commitments

- Name: **Hermes**, written as the lowercase wordmark "hermes" (heavy weight, tight tracking). The user asked to keep the current logo; its colour may follow the new palette.
- The Hermes messenger-bird illustration (`frontend/src/assets/hermesBird.svg`) exists and is used on the landing page.

## Evidence on Hand

- No real users, testimonials, metrics or institutional endorsements. Never invent them.
- Landing-page sample questions are illustrative and must read as a demo.

## Product Principles

1. **Glanceable first.** Anything on the teacher's live screen must be readable in one look from normal laptop distance; ranking and counts beat decoration.
2. **Asking must feel safe.** The anonymity choice is always clear, always reversible, and never ambiguous about who can see the author.
3. **Live state is never ambiguous.** Whether a session is live, ended or reconnecting is always visible.
4. **Don't interrupt the lesson.** No motion or alerts that pull the teacher's attention unless something actually changed.

## Accessibility & Inclusion

- Keyboard and screen-reader support already exists (focus traps in modals, aria-live, labelled controls); keep it.
- Minimum 44px touch targets on student surfaces (phones).
- WCAG AA contrast in both themes.
