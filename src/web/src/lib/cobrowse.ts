/**
 * Co-browse of the Zelvo portal (module 31, task S2): types of the API's answers and the rules the
 * requester's page applies before anything leaves the browser. The page is mirrored as its document
 * with rrweb (decision 16), never as video; masked parts never leave the browser, and the agent's
 * clicks and typing are requests the requester's page checks and carries out itself (decision 18).
 */

export type CobrowseState = "WaitingForAgent" | "Requested" | "Active" | "Ended";
export type CobrowseControl = "None" | "Requested" | "Granted";
export type CobrowseEndReason = "Requester" | "Agent" | "Declined" | "Expired" | "Idle" | "LeftPortal";

export interface CobrowseSession {
  id: string;
  state: CobrowseState;
  control: CobrowseControl;
  requesterId: string;
  requesterName: string;
  agentId: string | null;
  agentName: string | null;
  ticketId: string | null;
  ticketNumber: string | null;
  ticketType: string | null;
  chatSessionId: string | null;
  createdAt: string;
  acceptedAt: string | null;
  endedAt: string | null;
  endReason: CobrowseEndReason | null;
  expiresAt: string | null;
  agentNote: string | null;
}

export interface CobrowseCode {
  sessionId: string;
  code: string;
  expiresAt: string;
}

/** A batch of the requester's page for the agent. */
export interface PageBatch {
  events: unknown[];
  path: string | null;
  masked: boolean;
  snapshot: boolean;
}

export interface CobrowseCommand {
  kind: "highlight" | "pointer" | "click" | "type" | "scroll" | "snapshot";
  nodeId?: number | null;
  x?: number | null;
  y?: number | null;
  text?: string | null;
}

export interface Relayed<T> {
  sequence: number;
  payload: T | null;
}

export interface RelayResponse<T> {
  state: CobrowseState;
  control: CobrowseControl;
  items: Relayed<T>[];
}

/** Marks an element (and everything in it) that never leaves the browser. */
export const maskAttribute = "data-cobrowse";
export const maskSelector = `[${maskAttribute}="mask"]`;

/**
 * Pages that stay private as a whole: sign-in and account set-up, the person's account and privacy
 * pages, payments and the virtual agent's sign-in proof. The agent sees only that the requester is
 * on a private page.
 */
const privatePaths = [/^\/(account|account-setup|privacy|payments|assistant|sign-in-problem)(\/|$)/, /^\/auth(\/|$)/];

/** The path without the language prefix (/en/payments/1 → /payments/1). */
export function portalPath(pathname: string): string {
  const bare = pathname.replace(/^\/(en|ar)(?=\/|$)/, "");
  return bare === "" ? "/" : bare;
}

export function isPrivatePath(pathname: string): boolean {
  const path = portalPath(pathname);
  return privatePaths.some((pattern) => pattern.test(path));
}

/** Input types whose value is always masked. */
const secretInputTypes = new Set(["password", "hidden"]);

/** Whether an element's value or text must not leave the browser. */
export function isMaskedElement(element: Element | null | undefined): boolean {
  if (!element) return false;
  if (element.closest(maskSelector)) return true;
  if (element instanceof HTMLInputElement) {
    if (secretInputTypes.has(element.type)) return true;
    const autocomplete = element.autocomplete?.toLowerCase() ?? "";
    if (autocomplete.startsWith("cc-") || autocomplete === "one-time-code" || autocomplete.includes("password")) return true;
  }
  return false;
}

/** rrweb's input masking: every input passes through here and only masked ones are replaced. */
export function maskInput(text: string, element: HTMLElement | null): string {
  return isMaskedElement(element) ? "*".repeat(text.length) : text;
}

const typeableInputs = new Set(["text", "search", "email", "tel", "url", "number", "date", "time", "datetime-local", "month", "week"]);

export type RefusedReason = "no-control" | "private-page" | "masked" | "not-found" | "submit" | "outside" | "not-typeable";

/**
 * Whether the requester's page carries out an agent's click: only with control granted, never on a
 * private page or a masked element, never a button that sends a form and never a link out of the
 * portal (decision 18).
 */
export function clickRefusal(element: Element | null, granted: boolean, pathname: string, origin: string): RefusedReason | null {
  if (!granted) return "no-control";
  if (isPrivatePath(pathname)) return "private-page";
  if (!element || !(element instanceof HTMLElement)) return "not-found";
  if (isMaskedElement(element)) return "masked";
  const control = element.closest("button, input, a");
  if (control instanceof HTMLButtonElement && control.type === "submit" && control.form) return "submit";
  if (control instanceof HTMLInputElement && (control.type === "submit" || control.type === "image")) return "submit";
  if (control instanceof HTMLAnchorElement && control.href) {
    try {
      if (new URL(control.href, origin).origin !== origin) return "outside";
    } catch {
      return "outside";
    }
  }
  return null;
}

/** Whether the requester's page types the agent's text into an element. */
export function typeRefusal(element: Element | null, granted: boolean, pathname: string): RefusedReason | null {
  if (!granted) return "no-control";
  if (isPrivatePath(pathname)) return "private-page";
  if (!element) return "not-found";
  if (isMaskedElement(element)) return "masked";
  if (element instanceof HTMLTextAreaElement && !element.readOnly && !element.disabled) return null;
  if (element instanceof HTMLInputElement && typeableInputs.has(element.type) && !element.readOnly && !element.disabled) return null;
  return "not-typeable";
}

/**
 * Sets a field's value the way a person typing does, so React's controlled inputs see it: the
 * prototype's value setter, then an input event.
 */
export function typeInto(element: HTMLInputElement | HTMLTextAreaElement, text: string): void {
  const prototype = element instanceof HTMLTextAreaElement ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype;
  const setter = Object.getOwnPropertyDescriptor(prototype, "value")?.set;
  if (setter) setter.call(element, text);
  else element.value = text;
  element.dispatchEvent(new Event("input", { bubbles: true }));
  element.dispatchEvent(new Event("change", { bubbles: true }));
}

/** rrweb event types used here: a full snapshot follows a meta event. */
export const rrwebMeta = 4;
export const rrwebFullSnapshot = 2;

/** The most events one batch carries (the API takes up to 1,000). */
export const maxBatchEvents = 500;

/**
 * Splits the events waiting to be sent so a full snapshot (meta then snapshot) always starts its own
 * batch: the API drops earlier batches when a snapshot arrives.
 */
export function splitBatches(events: { type: number }[]): { events: { type: number }[]; snapshot: boolean }[] {
  const batches: { events: { type: number }[]; snapshot: boolean }[] = [];
  let current: { events: { type: number }[]; snapshot: boolean } | null = null;
  for (const event of events) {
    if (event.type === rrwebMeta || !current || current.events.length >= maxBatchEvents) {
      current = { events: [], snapshot: false };
      batches.push(current);
    }
    current.events.push(event);
    if (event.type === rrwebFullSnapshot) current.snapshot = true;
  }
  return batches;
}
