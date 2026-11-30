"""Tests of the Python SDK (task X2) with a server in memory."""

import asyncio
import base64
import hashlib
import hmac
import json
import secrets
import time
import unittest
import uuid

import httpx
from kiota_abstractions.base_request_configuration import RequestConfiguration

from zelvo_sdk import ZelvoApiError, ZelvoClient, ZelvoClientCredentials, ZelvoClientOptions, ZelvoETag, all_pages, if_match, verify_webhook
from zelvo_sdk.client import retry_delay
from zelvo_sdk.generated.api.v1.incidents.incidents_request_builder import IncidentsRequestBuilder
from zelvo_sdk.generated.models.create_incident_request import CreateIncidentRequest
from zelvo_sdk.generated.models.update_incident_request import UpdateIncidentRequest
from zelvo_sdk.mcp import parse_mcp

PAGE = json.dumps({"items": [{"id": "0191e9f4-0000-7000-8000-000000000001", "number": "INC-000001", "title": "Printer jam"}], "page": 1, "pageSize": 25, "totalCount": 1})


class FakeServer(httpx.AsyncBaseTransport):
    """Answers each request with the next queued answer and keeps what it got."""

    def __init__(self, answers):
        self.answers = list(answers)
        self.received: list[httpx.Request] = []

    async def handle_async_request(self, request):
        await request.aread()
        self.received.append(request)
        status, body, headers = self.answers.pop(0) if self.answers else (500, "", {})
        return httpx.Response(status, content=body.encode(), headers={"content-type": "application/json", **headers})


def client(server, **kwargs):
    kwargs.setdefault("api_key", "zvk_" + uuid.uuid4().hex)
    return ZelvoClient(ZelvoClientOptions(base_url="https://zelvo.example/", tenant="acme", transport=server, max_retry_delay=0.01, **kwargs))


class SdkTests(unittest.IsolatedAsyncioTestCase):
    async def test_requests_carry_the_key_and_tenant_and_answers_are_typed(self):
        key = "zvk_" + uuid.uuid4().hex
        server = FakeServer([(200, PAGE, {})])
        async with client(server, api_key=key) as zelvo:
            page = await zelvo.v1.incidents.get(RequestConfiguration(query_parameters=IncidentsRequestBuilder.IncidentsRequestBuilderGetQueryParameters(page=1, page_size=25)))
        self.assertEqual(page.items[0].number, "INC-000001")
        sent = server.received[0]
        self.assertEqual(sent.headers["x-api-key"], key)
        self.assertEqual(sent.headers["x-zelvo-tenant"], "acme")
        self.assertEqual(str(sent.url), "https://zelvo.example/api/v1/incidents?Page=1&PageSize=25")

    async def test_problem_details_become_typed_errors(self):
        server = FakeServer([(400, json.dumps({"code": "validation-failed", "title": "Invalid.", "errors": {"title": ["Give a title."]}}), {})])
        async with client(server) as zelvo:
            with self.assertRaises(ZelvoApiError) as caught:
                await zelvo.v1.incidents.post(CreateIncidentRequest())
        self.assertEqual(caught.exception.status, 400)
        self.assertEqual(caught.exception.code, "validation-failed")
        self.assertEqual(caught.exception.errors["title"], ["Give a title."])

    async def test_rate_limited_requests_are_sent_again_and_give_up_after_the_limit(self):
        server = FakeServer([(429, "{}", {"retry-after": "0"}), (429, "{}", {"ratelimit-reset": "0"}), (201, json.dumps({"number": "INC-000002"}), {})])
        async with client(server) as zelvo:
            created = await zelvo.v1.incidents.post(CreateIncidentRequest(title="Laptop"))
        self.assertEqual(created.number, "INC-000002")
        self.assertEqual(len(server.received), 3)
        self.assertTrue(all(b'"title": "Laptop"' in r.content or b'"title":"Laptop"' in r.content for r in server.received))

        busy = FakeServer([(429, json.dumps({"code": "rate-limited"}), {})] * 4)
        async with client(busy) as zelvo:
            with self.assertRaises(ZelvoApiError) as caught:
                await zelvo.v1.incidents.get()
        self.assertEqual(caught.exception.code, "rate-limited")
        self.assertEqual(len(busy.received), 4)

    async def test_client_credentials_are_kept_and_refreshed_after_a_401(self):
        first, second = uuid.uuid4().hex, uuid.uuid4().hex
        server = FakeServer([
            (200, json.dumps({"access_token": first, "expires_in": 300}), {}), (200, PAGE, {}), (200, PAGE, {}),
            (401, "{}", {}), (200, json.dumps({"access_token": second, "expires_in": 300}), {}), (200, PAGE, {}),
        ])
        credentials = ZelvoClientCredentials("https://zelvo.example/auth/realms/zelvo-acme/protocol/openid-connect/token", "zelvo-int-x", secrets.token_hex(16))
        async with client(server, api_key=None, client_credentials=credentials) as zelvo:
            for _ in range(3):
                await zelvo.v1.incidents.get()
        self.assertIn(b"grant_type=client_credentials", server.received[0].content)
        self.assertEqual(server.received[1].headers["authorization"], f"Bearer {first}")
        self.assertEqual(server.received[2].headers["authorization"], f"Bearer {first}")
        self.assertEqual(server.received[5].headers["authorization"], f"Bearer {second}")

    async def test_etags_are_read_and_sent_back_as_if_match(self):
        server = FakeServer([(200, json.dumps({"number": "INC-000003"}), {"etag": '"42"'}), (412, json.dumps({"code": "version-mismatch"}), {})])
        incident = uuid.UUID("0191e9f4-0000-7000-8000-000000000003")
        etag = ZelvoETag()
        async with client(server) as zelvo:
            with etag.capture():
                await zelvo.v1.incidents.by_id(incident).get()
            self.assertEqual(etag.value, '"42"')
            with self.assertRaises(ZelvoApiError) as caught:
                await zelvo.v1.incidents.by_id(incident).patch(UpdateIncidentRequest(title="New"), if_match(etag))
        self.assertTrue(caught.exception.version_mismatch)
        self.assertEqual(server.received[1].headers["if-match"], '"42"')

    async def test_paging_reads_every_page(self):
        pages = {1: ["a", "b"], 2: ["c", "d"], 3: ["e"]}

        async def fetch(page, size):
            return {"items": pages[page], "totalCount": 5}

        self.assertEqual([item async for item in all_pages(fetch, 2)], ["a", "b", "c", "d", "e"])

    async def test_mcp_tools_are_listed_and_called(self):
        sse = "event: message\ndata: " + json.dumps({"jsonrpc": "2.0", "id": 2, "result": {"content": [{"type": "text", "text": "ok"}]}}) + "\n\n"
        server = FakeServer([(200, json.dumps({"jsonrpc": "2.0", "id": 1, "result": {"tools": [{"name": "search_knowledge"}]}}), {}),
                             (200, sse, {"content-type": "text/event-stream"})])
        async with client(server) as zelvo:
            self.assertEqual((await zelvo.mcp.list_tools())[0]["name"], "search_knowledge")
            result = await zelvo.mcp.call_tool("search_knowledge", {"query": "printer"})
        self.assertEqual(result["content"][0]["text"], "ok")
        self.assertEqual(str(server.received[1].url), "https://zelvo.example/api/v1/mcp")
        self.assertIsNone(parse_mcp("not json", "application/json"))


class WebhookTests(unittest.TestCase):
    def test_signatures_are_checked_like_standard_webhooks(self):
        key = secrets.token_bytes(32)
        secret = "whsec_" + base64.b64encode(key).decode()
        message = "msg_" + uuid.uuid4().hex
        timestamp = str(int(time.time()))
        body = json.dumps({"type": "ticket.created", "data": {"number": "INC-000001"}})
        signature = "v1," + base64.b64encode(hmac.new(key, f"{message}.{timestamp}.{body}".encode(), hashlib.sha256).digest()).decode()
        other = "v1," + base64.b64encode(secrets.token_bytes(32)).decode()
        self.assertTrue(verify_webhook(secret, message, timestamp, signature, body))
        self.assertTrue(verify_webhook(secret, message, timestamp, f"{other} {signature}", body.encode()))
        self.assertFalse(verify_webhook(secret, message, timestamp, signature, body + " "))
        self.assertFalse(verify_webhook(secret, message, timestamp, other, body))
        self.assertFalse(verify_webhook(secret, message, timestamp, signature, body, now=time.time() + 360))

    def test_retry_waits(self):
        self.assertEqual(retry_delay(httpx.Response(429, headers={"retry-after": "2"}), 0, 60), 2)
        self.assertEqual(retry_delay(httpx.Response(429), 2, 60), 4)
        self.assertEqual(retry_delay(httpx.Response(429, headers={"retry-after": "120"}), 0, 1), 1)
        with self.assertRaises(ValueError):
            ZelvoClient(ZelvoClientOptions(base_url="https://zelvo.example"))


if __name__ == "__main__":
    unittest.main()
