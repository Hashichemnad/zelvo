# Screen recording and co-browse (module 31)

Module 31 (`m31-recording-cobrowse`, `LicensedModules.Phase4`) lets requesters show the service desk what they see: they **record their screen** (task S1) and, with S2, an agent **co-browses** their portal tab. Both are off for installations whose license does not include module 31: the endpoints answer 403 `module-not-licensed` and the web app hides the buttons.

## Screen recording (task S1)

Phase 4 plan decisions 14 and 15, built as recommended and still open for the product owner's confirmation.

### Where it is offered

- **Report an incident** (`/my-incidents/new`): beside the file input and J1's camera buttons. The kept recording waits with the other files and is uploaded once the incident exists, as a recording (no form upload is needed: the report's files have always gone up after the incident is made).
- **A requester's incident page** (`/my-incidents/{id}`): in the attachments panel while the incident is open.
- **The chat window** (portal and the chat widget on other websites): sent into the chat as a file (V1's chat files), moved to the ticket with the transcript.
- **The Create menu**: requesters get "Record my screen", which opens Report an incident with the recorder (`?record=1`).
- **An agent's request**: on the staff incident page, "Ask for a screen recording" (`POST /incidents/{id}/recording-requests`, `incidents.edit`) adds a public reply in the requester's language (`recording.request` in the notification texts) with a link to their incident that opens the recorder (`?record=1#record`). It goes to the requester like any reply (email, the portal, B5).

### Recording in the browser

`ScreenRecorder` (`src/web/src/components/recording`):

1. One click opens a **notice**: the screen may show personal data, close what should not be seen; the browser asks which tab, window or screen to share; the person watches the recording before it is sent. The microphone is a choice in the notice when the tenant allows it.
2. `navigator.mediaDevices.getDisplayMedia` (video only) and, when chosen, `getUserMedia({ audio: true })`; a refused microphone records without sound and says so.
3. `MediaRecorder` in WebM (VP9 or VP8 with Opus) or MP4, whichever of the tenant's allowed types the browser records, at a bit rate that keeps the longest recording under the attachment limit.
4. A **bar** fixed at the bottom of the page with "Recording", the elapsed time as a `timer` and **Stop**. Recording stops at the tenant's longest length, at 95 % of the attachment size limit, or when the person ends sharing in the browser.
5. A **preview** dialog plays the recording; **Keep and attach** uploads it, **Discard** asks once more and drops it. Nothing leaves the device before Keep.

Browsers that cannot record the screen (phones, frames whose page does not allow `display-capture`) show a short explanation and, beside J1's camera buttons, a **voice note** input (`capture` audio) when the tenant accepts an audio type.

### Upload and checks

A recording is an ordinary attachment. The existing uploads take `?recordingSeconds=`:

- `POST /incidents/{id}/attachments?recordingSeconds=…`: only the incident's requester (403 `recording-requester-only`);
- `POST /chat/sessions/{id}/files?recordingSeconds=…`: the chat's visitor.

`RecordingSettings.CheckAsync` refuses when module 31 is not licensed (403), recording is off (409 `recording-off`), the file is not `webm` or `mp4` (422 `recording-type`) or the length is outside 1 second to the longest plus 10 seconds (422 `recording-too-long`). Everything else is the attachment's own: the tenant's size limit and allowlist, the content check against the type, and the ClamAV scan before download. `ticket_attachments.recording_seconds` (migration `ScreenRecordings`) marks a recording; staff and requesters see "Screen recording, m:ss" on it. Because recordings are attachments, they follow attachment retention, F5's erasure and the copy of a person's data with no extra code.

`GET /recording` (open to the tenant's visitors, also through the web proxy for the chat widget) tells the browser whether recording is on, the longest length, the microphone, the size limit and which of WebM and MP4 the tenant accepts (recording counts as off while neither is allowed).

### Settings

Settings → Service desk → **Recording and co-browse** (`/settings/recording`, `settings.manage`; tenant setting `recording.settings`): on or off (on by default), the longest recording (30 seconds to 30 minutes, 5 minutes by default) and whether the microphone may be used. The page warns when the attachment allowlist has neither `webm` nor `mp4` (new tenants have both since M3; existing tenants keep their own list).

### Browser permissions

`Permissions-Policy: camera=(), microphone=(self), geolocation=(), display-capture=(self)` on the web app's pages (`next.config.ts`): screen capture and the microphone only for Zelvo's own origin, the camera still off (J1 uses the phone's camera app through file inputs). The chat widget's frame on other websites is created with `allow="display-capture; microphone"`; the embedding website's own policy may still refuse, and the chat then offers the voice note.

### Audit

`recording.requested` (the agent's request, with the reply), `tickets.attachment.recording-added` (with the length), chat file uploads with `recordingSeconds`, and changes of `recording.settings` through the settings store.

## Co-browse of the portal (task S2)

Decisions 16–18 of the Phase 4 plan, built as recommended and still open for the product owner's confirmation: **rrweb** (MIT, 2.4.0) mirrors the requester's portal tab as its **document**, not as video; events are **relayed through Zelvo** with the live channel saying when there is something new (no WebSockets); **nothing is recorded**.

### Starting a session

- **From a ticket or chat**: an agent holding `cobrowse.use` (agents and team leads; module 31) clicks **Co-browse** on the staff incident page (conversation tab) or on an active chat of a signed-in visitor (`POST /cobrowse/sessions` with `ticketId` or `chatSessionId`). The ticket must be one the agent may read; a chat must be the agent's own and its visitor signed in (409 `visitor-not-signed-in`). Agents never co-browse themselves (409 `own-ticket`), and a person has one open session at a time (409 `cobrowse-busy`).
- **"Get help"**: a signed-in person opens Help → **Get help with a code** (`/get-help`) and makes a six-digit code (`POST /me/cobrowse/code`: `RandomNumberGenerator`, only its SHA-256 kept, 10 minutes). The agent types it on **Co-browse sessions** (`/cobrowse`, "Join with a code"; Arabic-Indic digits accepted). Five wrong codes in ten minutes per agent answer 429 `cobrowse-code-tries`; an unknown or expired code 404 `cobrowse-code-unknown`.

Either way the session waits as `Requested` for 10 minutes; unanswered ones end as `Expired`.

### Consent and what is shared

Every page of a signed-in person with module 31 carries the **co-browse host** (`components/cobrowse/CobrowseHost.tsx`, in the locale layout). It looks for a request when the live channel says so (`cobrowseChanged` to the person) and every 30 seconds without it. The **first dialog** names the agent and says what they will see: this portal tab only, never other tabs, windows or the desktop; what stays hidden; that nothing is recorded; that Stop is always there. Nothing is sent before **Allow viewing** (`POST /me/cobrowse/{id}/accept`); **Not now** declines.

While the session runs, rrweb records the tab and the host sends batches every 0.5 s (`POST /me/cobrowse/{id}/events`, up to 1,000 events, 2 MB). A full snapshot starts its own batch, and the API then drops the earlier ones, so the agent always starts from the latest snapshot. **Masked at the source**, before anything leaves the browser:

- every input passes through `maskInput`: password and hidden fields, card fields (`autocomplete="cc-…"`), one-time codes and anything inside `[data-cobrowse="mask"]` are replaced with asterisks;
- text inside `[data-cobrowse="mask"]` is masked by rrweb; C1 form fields that hold personal data (`isPersonalData`: marked fields, signatures, Emirates ID, phone, email and IBAN formats, profile defaults for email, phone and Emirates ID) carry the attribute, and so does the co-browse bar itself;
- **private pages** are not recorded at all: sign-in (`/auth`), account set-up, the person's account pages, privacy, payments and the virtual agent's sign-in proof (`isPrivatePath`). The host stops rrweb there and sends only `masked: true`; the agent sees "the requester is on a page that stays private" until a full snapshot of the next public page arrives.

A **bar** at the bottom of the page ("… is viewing this tab", **Stop sharing**) stays visible for the whole session; it is a region with a name and is itself masked.

### What the agent sees and does

The agent's viewer (`/cobrowse/{id}`, `CobrowseViewer`) rebuilds the page with rrweb's `Replayer` in live mode inside its sandboxed frame (`allow-same-origin`, never scripts: rrweb replaces them), scaled to fit. Batches are read with `GET /cobrowse/sessions/{id}/events?after=` when the live channel says so and every 2 seconds without it (10 seconds with it, as a fallback).

- **Point** (always): a click on the replay, or the keyboard pointer (arrow keys, Shift for bigger steps, Enter), sends `highlight` with rrweb's id of the element under it, or `pointer` with its place; the requester's page outlines the element for 3 seconds and says so in its status line.
- **Control** only after a **second, separate consent**: the agent asks (`POST …/control`), the requester's page asks again (**Allow control** / **Keep control**, `PUT /me/cobrowse/{id}/control`) and can **Take back control** at any time. With control, the agent's clicks, typing and scrolling are *requests* (`click`, `type`, `scroll`) that the requester's page checks and carries out itself (`clickRefusal`, `typeRefusal`): never on a private page or a masked element, never a button that sends a form (only the requester sends forms), never a link out of the portal, typing only into text fields (React sees it as typing). Each refusal is said on the requester's bar. The API refuses `click`, `type` and `scroll` without control (409 `control-not-granted`).

### Ending

Either side ends it (`POST /me/cobrowse/{id}/end`, `POST /cobrowse/sessions/{id}/end`); the requester's tab ends it when it is closed, reloaded or leaves the portal (`pagehide`, `leftPortal`); `CobrowseJobs` (API, every minute, `zelvo_cobrowse_tenants()`, advisory lock per tenant) ends sessions **idle for 30 minutes** and requests not answered within 10. When a session ends **its relayed batches are deleted**; only the session row stays: who, when, the ticket or chat, how it ended and the agent's **note** (up to 2,000 characters, `PUT …/note`).

### Data and audit

`cobrowse_sessions` and `cobrowse_events` (row-level security, migration `Cobrowse`); the events table only holds batches of running sessions. Audited: `cobrowse.requested`, `cobrowse.code-created`, `cobrowse.joined`, `cobrowse.code-failed`, `cobrowse.accepted`, `cobrowse.control-requested`, `cobrowse.control-granted`, `cobrowse.control-refused`, `cobrowse.control-withdrawn`, `cobrowse.ended` (reason and seconds), `cobrowse.note`. The page itself never reaches the audit log.

**Co-browse sessions** (`/cobrowse`, Service desk in the side navigation) lists the agent's own sessions; team leads (`cobrowse.review`) see every session with the agents' notes. The agent's home lists their open sessions. Both permissions are never for integrations (for approval).

### Rate limits and browser policy

The relay has its own rate-limit bucket (`cobrowse`, 1,200 calls a minute per person; `RateLimitOptions.CobrowsePermits`), so a running session does not use up the person's ordinary API limit. The Content-Security-Policy needed no change: the replay frame is same-origin `about:blank`, inline styles were already allowed, images and fonts come from the site or `data:`, and rrweb never runs the page's scripts.

### Settings

Settings → Recording and co-browse gains **Agents may co-browse requesters' portal tabs** (`cobrowseEnabled`, on by default); off, starting answers 409 `cobrowse-off`. `GET /recording` says whether co-browse is on (`cobrowse`).

### Not built

MSP client scope (T1 is not built yet), co-browse from service requests and customer voice records (incidents and chats only), and co-browse of other websites or the desktop (out of scope by design).
