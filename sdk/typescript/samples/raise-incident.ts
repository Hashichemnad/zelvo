// Raise an incident with the Zelvo SDK (task X2). Integrations raise incidents through the MCP
// server's create_incident tool (the integration is made an AI agent in Settings → AI → MCP server;
// the change may wait for a person's approval there). People raise them in the portal.
//   ZELVO_URL=https://servicedesk.example.ae ZELVO_API_KEY=zvk_... ZELVO_REQUESTER_EMAIL=sara@example.ae node dist-test/samples/raise-incident.js "Printer jammed"
import { createZelvoClient, ZelvoApiError } from "../src/index.js";

const zelvo = createZelvoClient({ baseUrl: process.env.ZELVO_URL!, tenant: process.env.ZELVO_TENANT, apiKey: process.env.ZELVO_API_KEY! });
try {
  const answer = await zelvo.mcp.callTool("create_incident", {
    title: process.argv[2] ?? "Raised with the Zelvo SDK", description: "Sent by the TypeScript sample.",
    requesterEmail: process.env.ZELVO_REQUESTER_EMAIL!, impact: 2, urgency: 2,
  });
  console.log((answer.content as Array<{ text?: string }> | undefined)?.[0]?.text ?? JSON.stringify(answer));
} catch (error) {
  if (error instanceof ZelvoApiError) {
    console.error(`Refused: ${error.code} ${error.title ?? ""}`, error.errors);
    process.exitCode = 1;
  } else throw error;
}
