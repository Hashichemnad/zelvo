// Follow a service request until it is resolved or closed (task X2).
//   ZELVO_URL=... ZELVO_API_KEY=... node dist-test/samples/follow-request.js <service request id>
import { createZelvoClient } from "../src/index.js";

const zelvo = createZelvoClient({ baseUrl: process.env.ZELVO_URL!, tenant: process.env.ZELVO_TENANT, apiKey: process.env.ZELVO_API_KEY! });
const id = process.argv[2]!;
for (;;) {
  const request = await zelvo.v1.serviceRequests.byId(id).get();
  const step = request?.currentStep != null ? request.steps?.[request.currentStep]?.name?.en : undefined;
  console.log(`${request?.number}: ${request?.state}${step ? `, step ${step}` : ""}`);
  if (request?.state === "Resolved" || request?.state === "Closed") break;
  await new Promise((resolve) => setTimeout(resolve, 30_000));
}
