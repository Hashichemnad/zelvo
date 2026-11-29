"""Task X2: the SDK against a running installation (CI: the test installation).

Runs when ZELVO_SDK_URL, ZELVO_SDK_API_KEY and ZELVO_SDK_INCIDENT_ID are set (ZELVO_SDK_TENANT
optional); the key's integration needs incidents.read and incidents.edit.
"""

import datetime
import os
import unittest
import uuid

from kiota_abstractions.base_request_configuration import RequestConfiguration

from zelvo_sdk import ZelvoApiError, ZelvoClient, ZelvoClientOptions, ZelvoETag, all_pages, if_match
from zelvo_sdk.generated.api.v1.incidents.incidents_request_builder import IncidentsRequestBuilder
from zelvo_sdk.generated.models.create_incident_request import CreateIncidentRequest
from zelvo_sdk.generated.models.update_incident_request import UpdateIncidentRequest

URL, KEY, INCIDENT = os.environ.get("ZELVO_SDK_URL"), os.environ.get("ZELVO_SDK_API_KEY"), os.environ.get("ZELVO_SDK_INCIDENT_ID")


@unittest.skipUnless(URL and KEY and INCIDENT, "set ZELVO_SDK_URL, ZELVO_SDK_API_KEY and ZELVO_SDK_INCIDENT_ID")
class ContractTests(unittest.IsolatedAsyncioTestCase):
    async def test_reads_changes_and_lists_incidents_and_refusals_are_typed(self):
        incident = uuid.UUID(INCIDENT)
        async with ZelvoClient(ZelvoClientOptions(base_url=URL, api_key=KEY, tenant=os.environ.get("ZELVO_SDK_TENANT"))) as zelvo:
            self.assertEqual((await zelvo.v1.system.info.get()).product, "Zelvo")
            etag = ZelvoETag()
            with etag.capture():
                read = await zelvo.v1.incidents.by_id(incident).get()
            self.assertTrue(read.number.startswith("INC-"))
            self.assertIsNotNone(etag.value)
            stamp = datetime.datetime.now(datetime.timezone.utc).isoformat()
            await zelvo.v1.incidents.by_id(incident).patch(UpdateIncidentRequest(title=f"SDK contract test (Python) {stamp}"), if_match(etag))
            with self.assertRaises(ZelvoApiError) as stale:
                await zelvo.v1.incidents.by_id(incident).patch(UpdateIncidentRequest(title="Stale"), if_match(etag))
            self.assertEqual((stale.exception.status, stale.exception.code), (412, "version-mismatch"))
            with self.assertRaises(ZelvoApiError) as missing:
                await zelvo.v1.incidents.by_id(uuid.uuid4()).get()
            self.assertEqual(missing.exception.status, 404)
            with self.assertRaises(ZelvoApiError) as people:
                await zelvo.v1.incidents.post(CreateIncidentRequest(title="Not for integrations"))
            self.assertEqual(people.exception.code, "people-only")

            async def page(number, size):
                return await zelvo.v1.incidents.get(RequestConfiguration(query_parameters=IncidentsRequestBuilder.IncidentsRequestBuilderGetQueryParameters(page=number, page_size=size)))

            self.assertGreaterEqual(len([item async for item in all_pages(page, 1)]), 1)
