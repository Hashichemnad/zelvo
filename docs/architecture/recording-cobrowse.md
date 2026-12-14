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
