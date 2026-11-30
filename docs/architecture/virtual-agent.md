# Virtual agent on every channel (module 23)

Covers module 23 of `docs/requirements.md` ("Virtual agent (full)"):

- a conversational assistant in the portal, the chat widget, WhatsApp, Teams and the installable web app, in English and Arabic;
- it answers from knowledge and service FAQs, checks status, completes catalog requests by conversation and performs approved actions (task V2);
- it hands over to a human agent with the full conversation and the collected details.

Task V1 builds the channels, the answers, status checks and handover. Task V2 adds requests by conversation and approved actions.

Product owner decision 14 of the Phase 3 plan ("a switch per channel, off by default for WhatsApp, SMS and Teams") is built as recommended and is still open in the plan for confirmation. LANG-10 (Gulf dialect understood, Modern Standard Arabic answers) and GOV-8 (formal Arabic) apply to every answer.

## Code

| Piece | Where |
| --- | --- |
| The model's side: grounding blocks, the answer's JSON, citations | `src/api/Zelvo.Ai/Features/VirtualAgent.cs` |
| The conversation service for every channel, handover, the summary | `src/api/Zelvo.Api/Conversations/VirtualAgentConversations.cs` |
| What was collected (`chat_sessions.collected`) | `src/api/Zelvo.Api/Conversations/ConversationState.cs` |
| Service cards and FAQs the person may see | `src/api/Zelvo.Api/Conversations/ServiceGrounding.cs` |
| WhatsApp, SMS and Teams intake and the background answers | `src/api/Zelvo.Api/Conversations/VirtualAgentInbox.cs`, `IVirtualAgentInbox` in `src/api/Zelvo.Channels/Messaging/MessagingIntake.cs` |
| Web chat (E2, E5) with files and the summary | `src/api/Zelvo.Api/Channels/ChatEndpoints.cs` |
| Migration `VirtualAgentChannels` | `src/api/Zelvo.Data/Migrations` |
| Chat window (files, camera, service citations), agents' chat view (summary), Settings → Messaging switch | `src/web/src/components/channels/ChatWindow.tsx`, `AgentChats.tsx`, `MessagingPanel.tsx` |
| Demo seeder `v1-virtual-agent` | `src/api/Zelvo.Api/Demo/DemoVirtualAgentSeeder.cs` |

## One conversation service

Every conversation with the virtual agent is a `chat_sessions` row with its `chat_messages`, whatever the channel:

- `channel`: `Web` (a chat widget: the portal, the installable web app of J1 or another website; E2's widgets), `WhatsApp`, `Sms` or `Teams`.
- Web chats start from a widget (`widget_id`) and wait in its group's queue at handover.
- WhatsApp, SMS and Teams conversations start from the channel's contact (`messaging_channel_id`, `messaging_contact_id`), have the channel's group (`group_id`, may be empty) and no widget. A check constraint keeps the two kinds apart.

`VirtualAgentConversations.AnswerAsync` answers the person's newest message, the same way for every channel:

1. **The person.** Web chats: the signed-in person, else a visitor. WhatsApp and SMS: the account with the sender's phone number (E3's lookup). Teams: the linked account (E3's lookup of the Entra email). Everyone else is a visitor.
2. **The language** follows what the person writes (`AiText.LanguageOf`): Arabic, also Gulf dialect, gets formal Modern Standard Arabic; English gets English.
3. **What grounds the answer** (each a data block, never instructions):
   - published knowledge articles the person may read (E5's `KnowledgeGrounding`; external ones only for visitors);
   - with module 23, **services the person may see** (`ServiceGrounding`): listed services allowed by C2's access rules (the same rules as the catalog and search; hidden services never reach the model and are never cited), matched by English and Arabic word forms against name, summary, keywords and FAQ questions, plus the services already discussed; each with its summary, fee, delivery time, steps, required documents and up to ten FAQ entries, by reference (`s1`, `s2`, …);
   - with module 23 and a known person, **the person's own tickets** (`my-tickets`): the ten most recently changed of D2's My tickets (no parts of bundles, problems or changes), with number, title, record type, status (D2's steps or the service's own step; "waiting for your reply" when on hold for them) and **the team that has it, never a person**.
4. **The model** (AI feature `virtualAgent`, through the E4 gateway: masking, data blocks with a random marker, injection guards, AI log and audit) answers as JSON: the reply, the article numbers and service references it used, `handover`, and at handover a one-line `summary` in English for the member of staff. The person's name, email, phone number and employee number are masked before anything is sent. Read-only tools of customers' MCP servers (E6) still work as in E5; a tool that changes data hands over.
5. **The answer** is saved with its citations (`chat_messages.citations` for articles, `service_citations` for services) and, on WhatsApp, SMS and Teams, sent through E3's queue with the links of the articles (`/{lang}/help/articles/{id}`) and services (`/{lang}/catalog/{id}`) under "Sources:".
6. **What was collected** is kept in `chat_sessions.collected` (`ConversationState`, audited by length only): services discussed, the person's own ticket numbers they mentioned, the summary, files sent (and in V2 the request being filled in and the action asked for).

## Channels and the switch per channel (decision 14)

| Channel | Switch | Default |
| --- | --- | --- |
| Portal and installable web app (the portal's widget) | Settings → Live chat → "Virtual agent answers first" (`chat_widgets.virtual_agent`, E5) | off |
| Chat widgets on other websites | the same switch per widget | off |
| WhatsApp, SMS, Teams | Settings → Messaging → "The virtual agent answers first" (`messaging_channels.virtual_agent`, new) | off |

Each switch also needs the AI feature `virtualAgent` (Settings → AI → Features). The WhatsApp, SMS and Teams switch also needs **module 23** in the license (`m23-virtual-agent`, decision 22); without it, or while the feature is off or over the monthly limit, the channel raises tickets as in E3. Web chats keep E5's behaviour without module 23 (articles only).

### WhatsApp, SMS and Teams

`MessagingIntake` (E3) asks the virtual agent first when the channel's switch is on (`IVirtualAgentInbox`, implemented by the API's `VirtualAgentInbox`):

- Only **senders the channel accepts**: known people, or anyone when the channel accepts anyone (on Teams only with the email Teams reports). Others are refused without an answer, as in E3. Visitors get **no account** until a person takes over.
- A message that starts with the number of one of the **person's own tickets** goes to that ticket (E3), and ends a conversation in progress.
- On WhatsApp and SMS, while the person's ticket of the channel is **open** (not resolved or closed), their messages continue that ticket's conversation (E3). On Teams every new message starts with the virtual agent (E3 raised a new incident per message).
- A **voice note or file** while the virtual agent has the conversation hands it over: the ticket is made and the recording or file goes into it with E3's checks, malware scan and transcription.
- Otherwise the message is added to the person's conversation (`chat_sessions` of the contact in state `Assistant`, or a new one), the channel log entry is marked `virtual-agent`, and the webhook is answered at once.

The **answers come from the API's background job** `VirtualAgentJobs`, so providers' webhooks are never kept waiting for the model:

- woken at once by the intake (`VirtualAgentSignal`), else every `VirtualAgent:Interval` (2 seconds);
- tenant by tenant through `zelvo_virtual_agent_due_tenants()` (ids and slugs only; `SECURITY DEFINER`);
- each conversation under a two-minute lease (`chat_sessions.lease_until`, `FOR UPDATE SKIP LOCKED`), so several API instances share the work; a message that arrives while an answer is being made keeps the conversation waiting (`answer_due_at`) and is answered next;
- answers go out through E3's queue (`channel_messages`), so delivery, retries, the 24-hour WhatsApp window and the channel log are E3's;
- nothing runs without module 23 (`VirtualAgent:Jobs:Enabled` turns the job off).

Idle conversations end after 30 minutes like every chat (E2's idle job).

## Handover

The model hands over when the person asks for a person, sounds frustrated or the data does not cover the question; Zelvo hands over when the AI cannot answer at all (off, limit, provider error).

| Channel | Someone online | Nobody online |
| --- | --- | --- |
| Web chat | The chat joins the widget's group queue (E2, state `Waiting`) with the whole conversation; a `summary` message for staff comes first (never shown to the visitor) | The visitor is offered to leave the conversation as a message (E5); the incident's description starts with the summary |
| WhatsApp, SMS, Teams | The conversation becomes an **incident** on that channel (channel's category and group, else the assignment rules) for the person (an account is made as the channel allows, E3's rule), with the summary and the whole conversation as its description; the conversation ends (`ticket` event); the person is told a person takes over, and B5's "received" notification follows on the channel with the number; the ticket's own conversation then continues there (E3) | the same |

**The summary** (`VirtualAgentConversations.SummaryText`, in the conversation's language) names the virtual agent's one-line summary, the services discussed (code and name), the person's own tickets they mentioned and the files sent (V2 adds the request filled in so far). Handovers are audited (`channels.virtual-agent.handover` with the channel and the ticket).

**Transcripts** stay with the chat (`chat_messages`) and, once there is a ticket, with the ticket: E2 copies a web chat's transcript into the ticket's conversation when an agent makes or links a ticket, and messaging handovers put it in the description.

## Chat attachments

Files and photos in the chat widget and the portal chat, which E2 and J1 left out:

- `POST /chat/sessions/{id}/files` (multipart field `file`; the chat's token or the signed-in visitor): the tenant's size limit and file types (Settings → Attachments), content checked against its type, malware scan before anyone can download it (as every upload), 10 per chat in 10 minutes, audited `channels.chat.file-sent` (name, size, SHA-256). The file is a `ticket_attachments` row with `chat_session_id` and a chat message with `attachment_id`.
- `GET /chat/sessions/{id}/files/{fileId}` for the visitor and `GET /chat/sessions/{id}/agent/files/{fileId}` for agents of the chat's group (`chat.handle`, audited as a view), only once scanned clean (409 `attachment-not-available` before), never shown inline (`Content-Security-Policy: default-src 'none'; sandbox`, `nosniff`).
- The chat window offers "Attach a file" and, on phones and tablets, J1's "Take a photo" and "Record a video".
- Files move to the ticket the chat becomes or is added to (with the comment of their message when E2 copies the transcript); the form-upload clean-up (`zelvo_tenants_with_stale_form_uploads`, `FormUploadCleanupJob`) leaves chat files alone; erasure (F5) removes the files of a person's chats that never became a ticket.
- The web proxy lets visitors use the file paths and, fixing an E5 gap, the handover path (`lib/visitor-paths.ts`).

## API

| Endpoint | What changed |
| --- | --- |
| `PATCH/POST /messaging/channels` | `virtualAgent` (default false); answered in the channel |
| `GET /chat/sessions/{id}`, `/agent` | messages carry `services` (cited services: id, code, name) and `file`; the visitor's view leaves out the `summary` event |
| `POST /chat/sessions/{id}/files`, `GET …/files/{fileId}`, `GET …/agent/files/{fileId}` | new |

## Security and privacy

- Readers decide what grounds an answer: the person's search readers and C2's access rules; visitors only external articles and public services; the person's own tickets only, with the team and never the agent.
- Personal data is masked before the AI provider (E4); the summary and the collected state are kept with the chat (audited by length) and cleared by erasure and ticket anonymisation (F5).
- Webhooks stay fast (answers in the background); the AI never changes a ticket: handovers are Zelvo's own steps, audited.
- No new permissions; Settings → Messaging needs `channels.manage`, Settings → Live chat `channels.manage`, Settings → AI `ai.manage`.

## Tests

- `VirtualAgentChannelTests` (real PostgreSQL, the fake AI provider and fake messaging providers):
  - WhatsApp with the switch on: the status question is taken (no ticket), answered in the background from the person's own tickets with the team and without the agent's name or the phone number; the request for a person becomes a WhatsApp incident with the summary, the mentioned ticket and the conversation; the next message continues the ticket's conversation;
  - the switch is off by default (E3 raises the ticket); visitors on WhatsApp get no account, Arabic answers and the article's link;
  - the web chat cites a service whose FAQ answered, hidden services never reach the model, files are checked, kept and moved with their comment, and the agent sees the summary the visitor does not.
- E5's virtual agent tests, E2's chat tests, E3's messaging tests and J4's Teams tests still pass.
- Web: `channels.test.tsx` (service links, sending a file with the chat's token), `messaging.test.tsx` (the switch stays off), `visitor-paths.test.ts`.

## Not in V1

- Catalog requests by conversation and approved actions: task V2.
- Answers to voice notes: a voice note hands the conversation to a person (with E3's transcription in the ticket).
- Staff sending files in a chat.
