
order_service.py
Review the python order service in ai_coding/python folder. No other actions for now.
I'll review the Python order service. Let me explore the relevant files.

Bash List Python files in the python folder
IN
find /Users/khurpas/Downloads/Tests/AI_Coding_test/ai-coding/principal-engineer/python -type f -name "*.py" | head -100

OUT
/Users/khurpas/Downloads/Tests/AI_Coding_test/ai-coding/principal-engineer/python/app/models.py
/Users/khurpas/Downloads/Tests/AI_Coding_test/ai-coding/principal-engineer/python/app/__init__.py
/Users/khurpas/Downloads/Tests/AI_Coding_test/ai-coding/principal-engineer/python/app/main.py
/Users/khurpas/Downloads/Tests/AI_Coding_test/ai-coding/principal-engineer/python/tests/test_order_api.py
/Users/khurpas/Downloads/Tests/AI_Coding_test/ai-coding/principal-engineer/python/app/simulated/queue.py
/Users/khurpas/Downloads/Tests/AI_Coding_test/ai-coding/principal-engineer/python/app/simulated/__init__.py
/Users/khurpas/Downloads/Tests/AI_Coding_test/ai-coding/principal-engineer/python/app/simulated/cosmos.py
/Users/khurpas/Downloads/Tests/AI_Coding_test/ai-coding/principal-engineer/python/app/services/order_service.py
/Users/khurpas/Downloads/Tests/AI_Coding_test/ai-coding/principal-engineer/python/app/services/__init__.py
I'll read the order service and its related files to understand the full picture.

Read order_service.py
Read models.py
Read main.py
Read cosmos.py
Read queue.py
Read test_order_api.py
I've reviewed the Python order service. This is clearly a deliberate "fix-the-bugs" exercise — the tests in test_order_api.py encode the desired behavior, and order_service.py ships with BUG comments marking intentional defects. Here's my review.

Summary
The service is a FastAPI order API backed by simulated Cosmos DB containers and a simulated queue. The HTTP layer, models, and simulated dependencies are fine. All the correctness defects live in OrderService. There are four inline-marked bugs plus one unimplemented bonus.

Findings
BUG #1 — Idempotency-Key not enforced (order_service.py:57)
idempotency_key is threaded in from the header and stored on the order, but never checked. Repeated POSTs with the same key create duplicate orders (and would double-reserve inventory once BUG #2 is fixed). test_idempotency_returns_same_order expects the second call to return the same order id and inventory to only be reserved once (available 8, reserved 2). Fix requires looking up an existing order by idempotency key before creating a new one.

BUG #2 — No inventory / SKU validation, no reservation (order_service.py:59)
Orders are accepted regardless of whether the SKU exists or whether stock is available, and inventory counts are never updated. Tests expect:

Valid order decrements available and increments reserved (test_valid_order_reserves_inventory).
Oversell → 409, inventory untouched (test_oversell_rejected).
Unknown SKU → 409 (test_unknown_sku_rejected).
Note a correctness subtlety: validation and reservation must handle multiple lines atomically — check all lines first, then apply, otherwise a partially-valid multi-line order leaves inventory in an inconsistent state. Also consider duplicate SKUs across lines.

BUG #4 — Total ignores quantity (order_service.py:63)
total = sum(line.unitPrice for line in request.lines) should be sum(line.unitPrice * line.quantity ...). test_total_uses_quantity expects 35.0 (2×10 + 3×5), not 15.0. Trivial fix.

BUG #3 — Cancellation doesn't restore inventory (order_service.py:89)
cancel_order flips status to Cancelled but never returns reserved stock. test_cancel_restores_inventory expects available back to 10 and reserved back to 0. The cancel-idempotency test also confirms a second cancel must not double-restore — the early return on already-Cancelled at line 86 handles that, so restoration must happen only on the first transition.

Bonus — Saga/fulfillment processor unimplemented (order_service.py:25-26)
FulfillmentProcessor.drain() raises NotImplementedError. The two @pytest.mark.bonus tests want draining the queue to process OrderPlaced events, flip the order to Fulfilled, and publish an OrderFulfilled message. The _processed_order_ids set is already there as a hook for exactly-once processing.

Observations beyond the marked bugs
Concurrency: The reserve-check-then-write and cancel-restore sequences are read-modify-write with no locking. Against real Cosmos this is a lost-update / TOCTOU race (the SimulatedCosmosContainer has no optimistic-concurrency/etag support). Fine for the single-threaded TestClient, but worth flagging as a real-world distributed-systems concern given the file's framing.
OrderLine.quantity uses Field(...) with no gt=0 constraint — the non-positive check is done manually in create_order, which is fine, but a Field(gt=0) would push it to the validation layer.
No persistence of the SKU→order mapping needed for cancellation is missing; the order already stores its lines, so cancel can iterate them to restore.
That's the review — no changes made. Let me know if you'd like me to fix any of these (all five tests currently failing would go green), or dig deeper into any one.

Lets run the test cases to check for the issues. I ran pytest manually and see a test case failing. Review and share your finfings. do not make any code changes.
I'll run the tests to see the actual failures.

Bash Run pytest verbosely
IN
cd /Users/khurpas/Downloads/Tests/AI_Coding_test/ai-coding/principal-engineer/python && python -m pytest -v 2>&1 | tail -60

OUT
(eval):1: command not found: python
Bash Run pytest verbosely with python3
IN
python3 -m pytest -v 2>&1 | tail -70

OUT
/opt/homebrew/opt/python@3.14/bin/python3.14: No module named pytest
Bash Inspect project layout and configs
IN
ls -la; echo "---venv?---"; ls -d .venv venv 2>/dev/null; echo "---config---"; cat pyproject.toml pytest.ini setup.cfg tox.ini requirements*.txt 2>/dev/null

OUT
Exit code 1
total 16
drwxr-xr-x@ 7 khurpas  staff  224 Aug 21 15:10 .
drwxr-xr-x@ 6 khurpas  staff  192 Aug 21 15:05 ..
drwxr-xr-x@ 6 khurpas  staff  192 Aug 21 15:10 .pytest_cache
drwxr-xr-x@ 7 khurpas  staff  224 Aug 21 15:05 app
-rw-r--r--@ 1 khurpas  staff   96 Aug 21 15:05 pytest.ini
-rw-r--r--@ 1 khurpas  staff   72 Aug 21 15:05 requirements.txt
drwxr-xr-x@ 4 khurpas  staff  128 Aug 21 15:10 tests
---venv?---
---config---
[pytest]
testpaths = tests
pythonpath = .
markers =
    bonus: optional event-driven saga tests
fastapi>=0.124.0
uvicorn[standard]>=0.38.0
pytest>=9.0.0
httpx2>=0.28.1
pytest isn't installed in the default python. Let me find an environment that has it.

Bash Probe python interpreters for pytest and fastapi
IN
for p in python3.13 python3.12 python3.11 python3.10 python3; do echo "== $p =="; $p -c "import pytest, fastapi; print('OK', pytest.__version__, fastapi.__version__)" 2>&1; done; echo "== which pytest =="; which pytest 2>&1

OUT
Exit code 1
== python3.13 ==
(eval):1: command not found: python3.13
== python3.12 ==
Traceback (most recent call last):
  File "<string>", line 1, in <module>
ModuleNotFoundError: No module named 'pytest'
== python3.11 ==
(eval):1: command not found: python3.11
== python3.10 ==
(eval):1: command not found: python3.10
== python3 ==
Traceback (most recent call last):
  File "<string>", line 1, in <module>
    import pytest, fastapi; print('OK', pytest.__version__, fastapi.__version__)
    ^^^^^^^^^^^^^^^^^^^^^^
ModuleNotFoundError: No module named 'pytest'
== which pytest ==
pytest not found
No pytest available in any interpreter. The user ran it in their own environment. Let me set up a throwaway venv (no source changes) so I can reproduce the failure.

Bash Create venv and install requirements
IN
python3 -m venv /tmp/order_venv && /tmp/order_venv/bin/pip install -q -r requirements.txt 2>&1 | tail -15; echo "=== exit: $? ==="

OUT
[notice] A new release of pip is available: 26.1.2 -> 26.2.1
[notice] To update, run: /private/tmp/order_venv/bin/python3.14 -m pip install --upgrade pip
=== exit: 0 ===
Bash Run pytest verbosely in venv
IN
/tmp/order_venv/bin/python -m pytest -v 2>&1 | tail -60

OUT
E         + ea844230-cab9-44f4-9b83-ea76cbd0e8c3

tests/test_order_api.py:82: AssertionError
________________________ test_cancel_restores_inventory ________________________

    def test_cancel_restores_inventory() -> None:
        client = make_client()
        placed = client.post("/orders", json={"lines": [{"sku": "SKU-1", "quantity": 4, "unitPrice": 2.0}]})
        assert placed.status_code == 201
>       assert client.get("/inventory/SKU-1").json()["available"] == 6
E       assert 10 == 6

tests/test_order_api.py:99: AssertionError
__________________________ test_cancel_is_idempotent ___________________________

    def test_cancel_is_idempotent() -> None:
        client = make_client()
        placed = client.post("/orders", json={"lines": [{"sku": "SKU-1", "quantity": 4, "unitPrice": 2.0}]})
        assert placed.status_code == 201
>       assert client.get("/inventory/SKU-1").json()["available"] == 6
E       assert 10 == 6

tests/test_order_api.py:115: AssertionError
_______________________ test_drain_events_fulfills_order _______________________

    @pytest.mark.bonus
    def test_drain_events_fulfills_order() -> None:
        client = make_client()
        placed = client.post("/orders", json={"lines": [{"sku": "SKU-1", "quantity": 1, "unitPrice": 10.0}]})
    
        drained = client.post("/internal/drain-events")
>       assert drained.status_code == 200
E       assert 500 == 200
E        +  where 500 = <Response [500 Internal Server Error]>.status_code

tests/test_order_api.py:133: AssertionError
__________________ test_drain_events_publishes_orderfulfilled __________________

    @pytest.mark.bonus
    def test_drain_events_publishes_orderfulfilled() -> None:
        client = make_client()
        placed = client.post("/orders", json={"lines": [{"sku": "SKU-1", "quantity": 1, "unitPrice": 10.0}]})
    
        drained = client.post("/internal/drain-events")
>       assert drained.status_code == 200
E       assert 500 == 200
E        +  where 500 = <Response [500 Internal Server Error]>.status_code

tests/test_order_api.py:147: AssertionError
=========================== short test summary info ============================
FAILED tests/test_order_api.py::test_total_uses_quantity - assert 15.0 == 35.0
FAILED tests/test_order_api.py::test_valid_order_reserves_inventory - assert ...
FAILED tests/test_order_api.py::test_oversell_rejected - assert 201 == 409
FAILED tests/test_order_api.py::test_unknown_sku_rejected - assert 201 == 409
FAILED tests/test_order_api.py::test_idempotency_returns_same_order - Asserti...
FAILED tests/test_order_api.py::test_cancel_restores_inventory - assert 10 == 6
FAILED tests/test_order_api.py::test_cancel_is_idempotent - assert 10 == 6
FAILED tests/test_order_api.py::test_drain_events_fulfills_order - assert 500...
FAILED tests/test_order_api.py::test_drain_events_publishes_orderfulfilled - ...
========================= 9 failed, 3 passed in 0.45s ==========================
Bash Show top of pytest output
IN
/tmp/order_venv/bin/python -m pytest -v 2>&1 | head -25

OUT
============================= test session starts ==============================
platform darwin -- Python 3.14.6, pytest-9.1.1, pluggy-1.6.0 -- /private/tmp/order_venv/bin/python
cachedir: .pytest_cache
rootdir: /Users/khurpas/Downloads/Tests/AI_Coding_test/ai-coding/principal-engineer/python
configfile: pytest.ini
testpaths: tests
plugins: anyio-4.14.2
collecting ... collected 12 items

tests/test_order_api.py::test_health PASSED                              [  8%]
tests/test_order_api.py::test_create_order_returns_201_placed PASSED     [ 16%]
tests/test_order_api.py::test_total_uses_quantity FAILED                 [ 25%]
tests/test_order_api.py::test_valid_order_reserves_inventory FAILED      [ 33%]
tests/test_order_api.py::test_oversell_rejected FAILED                   [ 41%]
tests/test_order_api.py::test_unknown_sku_rejected FAILED                [ 50%]
tests/test_order_api.py::test_idempotency_returns_same_order FAILED      [ 58%]
tests/test_order_api.py::test_get_missing_order_404 PASSED               [ 66%]
tests/test_order_api.py::test_cancel_restores_inventory FAILED           [ 75%]
tests/test_order_api.py::test_cancel_is_idempotent FAILED                [ 83%]
tests/test_order_api.py::test_drain_events_fulfills_order FAILED         [ 91%]
tests/test_order_api.py::test_drain_events_publishes_orderfulfilled FAILED [100%]

=================================== FAILURES ===================================
___________________________ test_total_uses_quantity ___________________________
I ran the full suite. Here are my findings — no code changed.

Test run result: 9 failed, 3 passed (12 collected)
Run with a throwaway venv (Python 3.14.6, pytest 9.1.1) since no interpreter here had pytest/fastapi installed. Requirements installed cleanly.

Passing (3)
test_health
test_create_order_returns_201_placed
test_get_missing_order_404
These pass because they only exercise the happy path that is implemented — the app boots, creates an order, and returns 404 for a missing one.

Failing (9) — each maps directly to a marked BUG
Test	Assertion	Failure	Root cause
test_total_uses_quantity	total == 35.0	got 15.0	BUG #4 — total sums unitPrice, ignores quantity (order_service.py:63)
test_valid_order_reserves_inventory	available 7 / reserved 3	inventory unchanged	BUG #2 — no reservation applied
test_oversell_rejected	409	got 201	BUG #2 — no availability check
test_unknown_sku_rejected	409	got 201	BUG #2 — no SKU-existence check
test_idempotency_returns_same_order	same id	got two different UUIDs	BUG #1 — Idempotency-Key not enforced (order_service.py:57)
test_cancel_restores_inventory	available back to 6→10	stays 10 (never reserved)	BUG #2 + #3 — nothing reserved, and cancel doesn't restore
test_cancel_is_idempotent	available == 6	got 10	same as above
test_drain_events_fulfills_order	200	500	Bonus — FulfillmentProcessor.drain() raises NotImplementedError (order_service.py:26)
test_drain_events_publishes_orderfulfilled	200	500	same — drain unimplemented
Notes on the failures
test_cancel_restores_inventory / test_cancel_is_idempotent fail early — at line 99/115, before the cancel is even exercised. They assert available == 6 right after placing the order, which fails because BUG #2 means placement never reserves inventory. So these tests are blocked by BUG #2 first; BUG #3 (restore-on-cancel) is a second defect they'd catch once #2 is fixed.
The two bonus tests return HTTP 500, not an assertion mismatch — the NotImplementedError propagates as a server error (the TestClient uses raise_server_exceptions=False, so it surfaces as a 500 response rather than a raised exception).
All failures are consistent with the four inline BUG comments plus the intentionally-unimplemented bonus saga. No unexpected/incidental failures — the suite behaves exactly as the exercise framing predicts.
Want me to fix the bugs and get the suite green? The three non-bonus buckets (BUG #1, #2+#3, #4) cover 7 tests; the 2 bonus tests need the fulfillment processor implemented.

test_order_api.py#95-95
For each of the bugs identified, reivew and provide the ROOT cause, the fix to the API or test case and any other missing tests that are applicable for good test coverage. Please do not chagne the code or write any new test yet.
Here's the per-bug analysis. Nothing changed — this is analysis only. For each I give the root cause, the fix location (API vs test), and missing test coverage. I've noted where a fix interacts with another bug, and reused what already exists (e.g. SimulatedCosmosContainer.query).

BUG #1 — Idempotency-Key not enforced
Root cause. order_service.py:51-74 accepts idempotency_key, stores it on the Order, but never looks it up. Every call runs uuid4() and create_item, so a replay creates a second order (and, once BUG #2 is fixed, would double-reserve stock). test_idempotency_returns_same_order gets two different UUIDs.

Fix — API. Before generating a new order, if idempotency_key is provided, find an existing order with a matching idempotencyKey and return it instead of creating. Reuse the existing self.orders.query(predicate) helper (cosmos.py:25) rather than adding a new index. This lookup must happen before reservation (BUG #2), so a replay does not reserve again — the test pins reserved == 2 after two identical calls. Return 200 on replay / 201 on first (the test accepts either).

Missing tests.

Replay returns the full identical body (total, lines, status), not just matching id.
Replay does not enqueue a second OrderPlaced message (no duplicate events — currently untestable-by-omission).
Same key + different payload → defined conflict behavior (409 is the conventional choice; today it would silently return the original).
Two different keys, same payload → two distinct orders.
No key provided → each call creates a new order (pin current behavior so a future dedup change can't regress it).
BUG #2 — No SKU/availability validation, no reservation
Root cause. order_service.py:59-72 never reads the inventory container. It doesn't check SKU existence or availability and never writes available/reserved back. Hence 201 where 409 is expected, and inventory stays flat.

Fix — API. Validate all lines first, then mutate — atomically:

Aggregate required quantity per SKU (a single order can list the same SKU on two lines — must sum, not check independently).
For each SKU: read_item; if None → reject (unknown SKU); if available < required → reject (oversell).
Only if every line passes, apply available -= qty, reserved += qty and replace_item.
The validate-all-before-mutate ordering matters: a multi-line order where line 2 is bad must leave line 1's SKU untouched. test_oversell_rejected explicitly asserts available == 10 after rejection.

Fix — test (a design gap to flag, not silently honor). Both test_oversell_rejected and test_unknown_sku_rejected expect 409. Semantically, unknown SKU is a 404/422 (bad request) while oversell is a 409 (state conflict). The tests conflate them. I'd match the tests (both 409) to keep them green, but flag that ideally they should assert distinct codes and distinct detail messages. That's a test-quality call for you.

Missing tests.

Atomicity: multi-line order with one unknown/oversold line → whole order rejected, all SKUs unchanged.
Duplicate SKU across lines summing beyond available → rejected.
Exact boundary: reserve exactly available → succeeds, available hits 0, reserved full.
Zero-stock SKU (SKU-3, available 0) → any positive order rejected.
Distinguish the unknown-SKU vs oversell detail payloads.
BUG #3 — Cancel doesn't restore inventory
Root cause. order_service.py:82-93 flips status to Cancelled and persists, but never iterates order["lines"] to move reserved back to available.

Important nuance on the failing test you selected. test_cancel_restores_inventory currently fails at line 99 (available == 6), before the cancel is even called — i.e. it's blocked by BUG #2 (placement never reserved), not by BUG #3. BUG #3 is the second defect this test catches, only reachable once #2 is fixed. Same for test_cancel_is_idempotent.

Fix — API. On the first transition to Cancelled only, for each line: available += qty, reserved -= qty, then replace_item. The existing early-return when status == "Cancelled" (line 86) already prevents double-restore — keep restoration below that guard.

Missing tests.

Cancel a missing order → 404 (there is a get missing-order test but no cancel-missing test).
Multi-line cancel restores each SKU by its own quantity.
OrderCancelled event published exactly once (not on the idempotent second cancel).
Cancel a Fulfilled order (bonus interaction): define whether it's allowed and whether reserved has already been consumed — currently undefined.
BUG #4 — Total ignores quantity
Root cause. order_service.py:63: total = sum(line.unitPrice for line in request.lines) drops the * line.quantity factor. test_total_uses_quantity expects 35.0, gets 15.0.

Fix — API. total = sum(line.unitPrice * line.quantity for line in request.lines). One-liner.

Secondary flag (not test-required). total is a float (models.py:15,23). Money as binary float invites rounding drift (0.1 * 3). Real fix is Decimal or integer minor units — out of scope for the exercise but worth noting for a "principal engineer" review.

Missing tests.

Single line, quantity > 1.
Float-precision case (e.g. unitPrice 0.1, quantity 3) to expose the float concern.
Total correctness when the same SKU appears on multiple lines.
Bonus — FulfillmentProcessor.drain() unimplemented → HTTP 500
Root cause. order_service.py:25-26 raises NotImplementedError; drain_events (line 101) has no guard, so it surfaces as a 500 (TestClient runs with raise_server_exceptions=False).

Fix — API. Implement drain(): scan queue messages, and for each OrderPlaced event load the order, set status Fulfilled, replace_item, publish OrderFulfilled, and return the count. The _processed_order_ids set (line 23) is the intended exactly-once guard.

Design constraint to flag. SimulatedQueue only supports send_message / messages / count (queue.py) — there is no receive/delete/dequeue. So drain must read messages, filter for OrderPlaced, and dedupe via _processed_order_ids (it cannot pop). This also means the queue accumulates OrderFulfilled alongside the originals, so filtering by type is mandatory. Also, per the project's error-handling rules, the boundary drain_events should return a structured error rather than let an exception 500 — but the real fix is implementing the method.

Missing tests.

Draining twice processes each order once (exactly-once via _processed_order_ids) — count is 0 on the second drain.
A cancelled order is not fulfilled by drain.
Fulfillment's effect on inventory (does reserved convert/decrement on fulfill?) — currently undefined by the tests.
Cross-cutting test gaps (independent of the 5 bugs)
The validation branches already in create_order (lines 52-55) have no tests:

Empty lines → 400.
quantity <= 0 → 400 (and consider moving this to Field(gt=0) on models.py:14 so it's a 422 validation error at the boundary rather than a manual 400).
ConfigDict(extra="forbid") on CreateOrderRequest/OrderLine is absent — per the project's validation rules, unexpected fields should be rejected; a test would pin that.
Per the repo conventions, several of these clusters (400 validation cases, total variants, per-SKU reservation cases) are natural pytest.mark.parametrize candidates rather than duplicated bodies.

Want me to proceed to fixes + the new tests next, or hold?

lets start with fixing the BUG # 1 - Idempotency-Key not enforced. The minimal change that addresses teh root case. Do not refactor the surrounding code, dont tough any unrelated files. dont change the test.
Proceeding with the minimal fix for BUG #1 only. I'll insert an idempotency lookup at the BUG #1 comment, reusing the existing self.orders.query helper — no other changes.

Edit order_service.py
Added 4 lines
Now let me verify the behavior with the tests.

Bash Run the idempotency test
IN
/tmp/order_venv/bin/python -m pytest tests/test_order_api.py::test_idempotency_returns_same_order -v 2>&1 | tail -30

OUT
============================= test session starts ==============================
platform darwin -- Python 3.14.6, pytest-9.1.1, pluggy-1.6.0 -- /private/tmp/order_venv/bin/python
cachedir: .pytest_cache
rootdir: /Users/khurpas/Downloads/Tests/AI_Coding_test
plugins: anyio-4.14.2
collecting ... ERROR: file or directory not found: tests/test_order_api.py::test_idempotency_returns_same_order

collected 0 items

============================ no tests ran in 0.01s =============================
Bash Run idempotency test from correct dir
IN
cd /Users/khurpas/Downloads/Tests/AI_Coding_test/ai-coding/principal-engineer/python && /tmp/order_venv/bin/python -m pytest tests/test_order_api.py::test_idempotency_returns_same_order -v 2>&1 | tail -30

OUT
cachedir: .pytest_cache
rootdir: /Users/khurpas/Downloads/Tests/AI_Coding_test/ai-coding/principal-engineer/python
configfile: pytest.ini
plugins: anyio-4.14.2
collecting ... collected 1 item

tests/test_order_api.py::test_idempotency_returns_same_order FAILED      [100%]

=================================== FAILURES ===================================
_____________________ test_idempotency_returns_same_order ______________________

    def test_idempotency_returns_same_order() -> None:
        client = make_client()
        payload = {"lines": [{"sku": "SKU-1", "quantity": 2, "unitPrice": 10.0}]}
    
        first = client.post("/orders", json=payload, headers={"Idempotency-Key": "k1"})
        second = client.post("/orders", json=payload, headers={"Idempotency-Key": "k1"})
    
        assert first.status_code == 201
        assert second.status_code in (200, 201)
        assert first.json()["id"] == second.json()["id"]
    
        inventory = client.get("/inventory/SKU-1")
>       assert inventory.json()["available"] == 8
E       assert 10 == 8

tests/test_order_api.py:85: AssertionError
=========================== short test summary info ============================
FAILED tests/test_order_api.py::test_idempotency_returns_same_order - assert ...
============================== 1 failed in 0.17s ===============================
BUG #1 is fixed. The test now progresses past the idempotency assertions and fails later, at line 85 — the inventory check — which belongs to BUG #2 (no reservation yet). Let me confirm nothing else regressed.

Bash Run full suite to check for regressions
IN
/tmp/order_venv/bin/python -m pytest 2>&1 | tail -15

OUT
E       assert 500 == 200
E        +  where 500 = <Response [500 Internal Server Error]>.status_code

tests/test_order_api.py:147: AssertionError
=========================== short test summary info ============================
FAILED tests/test_order_api.py::test_total_uses_quantity - assert 15.0 == 35.0
FAILED tests/test_order_api.py::test_valid_order_reserves_inventory - assert ...
FAILED tests/test_order_api.py::test_oversell_rejected - assert 201 == 409
FAILED tests/test_order_api.py::test_unknown_sku_rejected - assert 201 == 409
FAILED tests/test_order_api.py::test_idempotency_returns_same_order - assert ...
FAILED tests/test_order_api.py::test_cancel_restores_inventory - assert 10 == 6
FAILED tests/test_order_api.py::test_cancel_is_idempotent - assert 10 == 6
FAILED tests/test_order_api.py::test_drain_events_fulfills_order - assert 500...
FAILED tests/test_order_api.py::test_drain_events_publishes_orderfulfilled - ...
========================= 9 failed, 3 passed in 0.21s ==========================
Done. BUG #1 is fixed with a minimal, self-contained change; no regressions.

What I changed
order_service.py:57-61 — added an idempotency lookup right at the BUG #1 comment:


if idempotency_key is not None:
    existing = self.orders.query(lambda o: o.get("idempotencyKey") == idempotency_key)
    if existing:
        return ServiceResult(200, existing[0])
Reuses the existing SimulatedCosmosContainer.query helper — no new state, no new fields, no touched files or tests.
Placed before order creation/reservation, so a replay short-circuits and can never create a second order (or, once BUG #2 lands, double-reserve).
Returns 200 on replay (the test accepts 200 or 201); None key falls through to normal creation, so existing behavior is unchanged.
Verification
test_idempotency_returns_same_order now passes its idempotency assertions — the two POSTs return the same order id (previously two different UUIDs). It now fails later, at line 85 (available == 8), which is a BUG #2 concern (no inventory reservation yet), not BUG #1.
Full suite: still 9 failed, 3 passed — no regressions. The idempotency test can only turn fully green once BUG #2 (reservation) is also fixed, since it asserts post-reservation inventory.
Want me to move on to BUG #2 (SKU/availability validation + reservation) next?

test_order_api.py
proceed with reviewing and fixing the BUG #2 — No SKU/availability validation, no reservation.  reivew and provide the ROOT cause, the fix to the API or test case and any other missing tests that are applicable for good test coverage. Please do not chagne the code or write any new test yet.
Reviewing BUG #2 in the context of the current (post-BUG-#1) code. No code or test changes — analysis only.

BUG #2 — No SKU/availability validation, no reservation
Root cause
order_service.py:64-79 builds the Order and persists it without ever touching the inventory container. Three distinct omissions:

No SKU-existence check — a line with SKU-X is never validated against self.inventory, so unknown SKUs are accepted (201 instead of 409).
No availability check — available is never compared to requested quantity, so an order for 99 of a stock-10 SKU succeeds (oversell).
No reservation write — even for valid orders, available is never decremented and reserved never incremented, so inventory stays flat.
The inventory items already exist and are seeded (_seed_inventory, order_service.py:43-49) with available/reserved fields (models.py:6-9); nothing reads or updates them.

Fix — API (validate-all-then-mutate, two passes)
Between the quantity guards and order creation, insert:

Aggregate required quantity per SKU across all lines. A single order can list the same SKU on two lines — these must sum, not be checked independently, or duplicate lines slip past the availability check.
Validation pass (mutate nothing): for each distinct SKU, self.inventory.read_item(sku); if None → return 409 unknown SKU; if item["available"] < required → return 409 oversell.
Apply pass (only if every SKU passed): for each, available -= required, reserved += required, then self.inventory.replace_item(item).
The two-pass ordering is the critical correctness point: a multi-line order where line 2 is invalid must leave line 1's SKU untouched. test_oversell_rejected asserts available == 10 after rejection — a naive reserve-as-you-go loop would fail that on multi-line orders.

Reuse the existing read_item / replace_item helpers (cosmos.py:21,28) — no new container methods needed.

Fix — test (design gap to flag, not silently accept)
test_oversell_rejected and test_unknown_sku_rejected both expect 409. Semantically these are different: unknown SKU is a bad request (404/422), oversell is a state conflict (409). I'll match the tests (both 409) so they pass, but flag that ideally they'd assert distinct status codes and distinct detail messages. That's your call — changing it means editing the tests, which you've asked me not to do.

Interaction with already-fixed BUG #1
The BUG #1 lookup returns early before this validation/reservation block, so an idempotent replay correctly skips re-reservation. Once BUG #2 lands, test_idempotency_returns_same_order should fully pass (reserved 2, available 8 after two identical calls). No ordering change needed — just confirming the new code goes after the idempotency guard.

Missing tests (for good coverage)
Atomicity: multi-line order where one line is unknown/oversold → whole order rejected (409), all SKUs unchanged (the single-line tests don't exercise the two-pass guarantee).
Duplicate SKU across lines summing beyond available → rejected (guards the per-SKU aggregation).
Exact-boundary reservation: order equal to available → succeeds, available → 0, reserved full.
Zero-stock SKU (SKU-3, available 0) → any positive quantity rejected.
Multi-line valid order reserves each SKU independently by its own quantity (test_valid_order_reserves_inventory only covers one line).
Distinct detail payloads for unknown-SKU vs oversell (if you adopt the test-side change above).
Say the word and I'll implement the minimal API fix (two-pass validate-then-reserve), same constraints as before — no refactor, no test changes.

order_service.py#64-79
Lets implement the fix for Bug#2. provide the required updates. Do not change any other parts of the code. provde the updates for a review before making the changes.
I'm in plan mode, so I'll present the exact change for your review rather than editing. Let me write it to the plan file and surface it for approval.

Write hi-wondrous-dawn.md
69 lines
# Fix BUG #2 — SKU/availability validation + inventory reservation

## Context
`OrderService.create_order` persists orders without ever consulting the `inventory`
container: it doesn't check that a SKU exists, doesn't check availability (oversell),
and never writes back `available`/`reserved`. This makes 4 tests fail
(`test_valid_order_reserves_inventory`, `test_oversell_rejected`,
`test_unknown_sku_rejected`, and the inventory assertion in
`test_idempotency_returns_same_order`). BUG #1 (idempotency) is already fixed and its
early-return sits above this block, so replays correctly skip re-reservation.

Goal: minimal, self-contained fix — no refactor, no changes to other bugs (BUG #4 total
stays as-is), no test edits, no new container methods.

## Change — single insertion in `create_order`

File: `ai-coding/principal-engineer/python/app/services/order_service.py`

Replace the BUG #2 comment block (currently just a comment, lines ~59-60) with a
two-pass **validate-then-mutate** implementation. Insert it after the BUG #1 idempotency
guard and before the `# BUG #4` / `total = ...` line:

```python
        # BUG #2: reserve inventory. Validate every line first, then mutate, so a
        # partially-invalid multi-line order leaves inventory untouched.
        required: dict[str, int] = {}
        for line in request.lines:
            required[line.sku] = required.get(line.sku, 0) + line.quantity

        reserved_items: dict[str, dict] = {}
        for sku, quantity in required.items():
            item = self.inventory.read_item(sku)
            if item is None:
                return ServiceResult(409, {"detail": f"unknown sku: {sku}"})
            if item["available"] < quantity:
                return ServiceResult(409, {"detail": f"insufficient inventory for sku: {sku}"})
            reserved_items[sku] = item

        for sku, quantity in required.items():
            item = reserved_items[sku]
            item["available"] -= quantity
            item["reserved"] += quantity
            self.inventory.replace_item(item)
```

### Why this shape
- **Per-SKU aggregation** (`required`) sums duplicate SKUs across lines so they can't
  slip past the availability check individually.
- **Two passes**: validation reads all SKUs and returns 409 before any write; the apply
  pass runs only when every line is valid → satisfies `test_oversell_rejected`'s
  "inventory unchanged after rejection" assertion, including multi-line orders.
- **409 for both** unknown-SKU and oversell matches the existing tests. (Semantically
  unknown-SKU is closer to 404/422 — flagged, but not changed since that would require
  editing tests.)
- `read_item` returns a deepcopy ([cosmos.py:21-23](ai-coding/principal-engineer/python/app/simulated/cosmos.py#L21-L23)), so mutating
  `item` locally then `replace_item` is safe. Reuses existing helpers only.

## Verification
```bash
/tmp/order_venv/bin/python -m pytest -q   # from python/ dir
```
Expected: `test_valid_order_reserves_inventory`, `test_oversell_rejected`,
`test_unknown_sku_rejected`, and `test_idempotency_returns_same_order` now pass.
`test_total_uses_quantity` still fails (BUG #4), cancel/drain tests still fail
(BUG #3 / bonus). Net: 7 passed, 5 failed (down from 9 failed).

## Out of scope (not touched)
BUG #3 (cancel restore), BUG #4 (total), bonus drain, and all test files.
Here's the exact change for BUG #2, for your review before I apply it.

File: order_service.py — single insertion in create_order, replacing the BUG #2 comment (after the BUG #1 guard, before the total = ... line). Nothing else touched.


        # BUG #2: reserve inventory. Validate every line first, then mutate, so a
        # partially-invalid multi-line order leaves inventory untouched.
        required: dict[str, int] = {}
        for line in request.lines:
            required[line.sku] = required.get(line.sku, 0) + line.quantity

        reserved_items: dict[str, dict] = {}
        for sku, quantity in required.items():
            item = self.inventory.read_item(sku)
            if item is None:
                return ServiceResult(409, {"detail": f"unknown sku: {sku}"})
            if item["available"] < quantity:
                return ServiceResult(409, {"detail": f"insufficient inventory for sku: {sku}"})
            reserved_items[sku] = item

        for sku, quantity in required.items():
            item = reserved_items[sku]
            item["available"] -= quantity
            item["reserved"] += quantity
            self.inventory.replace_item(item)
Design notes:

Two-pass validate-then-mutate — validation returns 409 before any write, so a multi-line order with one bad line leaves all inventory untouched (test_oversell_rejected asserts this).
Per-SKU aggregation sums duplicate SKUs across lines so they can't individually pass the availability check.
Both errors return 409 to match the existing tests; I flagged (but did not change) that unknown-SKU is semantically closer to 404/422 — that would require editing tests, which you've excluded.
Reuses existing read_item/replace_item only; read_item returns a deepcopy, so local mutation + replace_item is safe. BUG #4 (total) is left as-is.
Expected after applying: test_valid_order_reserves_inventory, test_oversell_rejected, test_unknown_sku_rejected, and test_idempotency_returns_same_order pass → 7 passed, 5 failed (BUG #3, #4, and bonus still open).

Claude’s Plan hi-wondrous-dawn.md
User approved the plan
Applying the approved change.

Edit order_service.py
Added 18 lines
Bash Run full suite after BUG #2 fix
IN
cd /Users/khurpas/Downloads/Tests/AI_Coding_test/ai-coding/principal-engineer/python && /tmp/order_venv/bin/python -m pytest -q 2>&1 | tail -15

OUT
        placed = client.post("/orders", json={"lines": [{"sku": "SKU-1", "quantity": 1, "unitPrice": 10.0}]})
    
        drained = client.post("/internal/drain-events")
>       assert drained.status_code == 200
E       assert 500 == 200
E        +  where 500 = <Response [500 Internal Server Error]>.status_code

tests/test_order_api.py:147: AssertionError
=========================== short test summary info ============================
FAILED tests/test_order_api.py::test_total_uses_quantity - assert 15.0 == 35.0
FAILED tests/test_order_api.py::test_cancel_restores_inventory - assert 6 == 10
FAILED tests/test_order_api.py::test_cancel_is_idempotent - assert 6 == 10
FAILED tests/test_order_api.py::test_drain_events_fulfills_order - assert 500...
FAILED tests/test_order_api.py::test_drain_events_publishes_orderfulfilled - ...
5 failed, 7 passed in 0.23s
BUG #2 is fixed, exactly as planned: 7 passed, 5 failed (down from 9 failed).

What changed
order_service.py:59-78 — a two-pass validate-then-reserve block replacing the BUG #2 comment. No other code touched, no tests changed.

Verification
Now passing (were failing on BUG #2):

test_valid_order_reserves_inventory — reserves correctly (available 7 / reserved 3)
test_oversell_rejected — 409, inventory untouched
test_unknown_sku_rejected — 409
test_idempotency_returns_same_order — now fully green (BUG #1 + #2 together: available 8 / reserved 2)
Remaining 5 failures are the still-open bugs, as expected:

test_total_uses_quantity → BUG #4 (total ignores quantity)
test_cancel_restores_inventory, test_cancel_is_idempotent → BUG #3 — note these now fail later (6 == 10): placement correctly reserves down to 6, but cancel doesn't restore back to 10. That's the real BUG #3 defect now surfacing, no longer blocked by BUG #2.
test_drain_events_* → bonus (drain unimplemented, 500)
Want me to proceed to BUG #4 (the one-line total fix) or BUG #3 (cancel restore) next?

order_service.py#83-97
YEs, lets proceed with Bug#4 and follow the same steps. Provide a review with suggested changes. Do not make the changes and provide the update so I can review and accept or deny
Here's the review and proposed change for BUG #4. Nothing modified — waiting for your accept/deny.

BUG #4 — Total ignores quantity
Root cause
order_service.py:84:


total = sum(line.unitPrice for line in request.lines)
It sums only the per-line unitPrice and drops the quantity factor entirely. So an order for 2×$10 + 3×$5 totals $15 instead of $35. test_total_uses_quantity expects 35.0.

Proposed change (one line)

total = sum(line.unitPrice * line.quantity for line in request.lines)
That's the whole fix — multiply each line's unit price by its quantity before summing. No other code touched, no test changes.

Notes
quantity is guaranteed positive at this point (the line.quantity <= 0 guard at order_service.py:54 returns 400 earlier), so no defensive handling needed.
Flag, not part of this fix: total/unitPrice are float (models.py:15,23). Money as binary float can drift (e.g. 0.1 * 3). The test uses clean values so it'll pass, but for real money Decimal or integer minor-units is the correct call — out of scope here since it'd change the model and isn't required by the tests.
Expected result after applying
test_total_uses_quantity passes → 8 passed, 4 failed. Remaining: BUG #3 (2 cancel tests) and the bonus drain (2 tests).

Approve and I'll apply it, then run the suite.

order_service.py
Lets proceed with the fix. provide the fix details for a review.
Applying the BUG #4 fix.

Edit order_service.py
Removed 1 line
Bash Run full suite after BUG #4 fix
IN
cd /Users/khurpas/Downloads/Tests/AI_Coding_test/ai-coding/principal-engineer/python && /tmp/order_venv/bin/python -m pytest -q 2>&1 | tail -10

OUT
E       assert 500 == 200
E        +  where 500 = <Response [500 Internal Server Error]>.status_code

tests/test_order_api.py:147: AssertionError
=========================== short test summary info ============================
FAILED tests/test_order_api.py::test_cancel_restores_inventory - assert 6 == 10
FAILED tests/test_order_api.py::test_cancel_is_idempotent - assert 6 == 10
FAILED tests/test_order_api.py::test_drain_events_fulfills_order - assert 500...
FAILED tests/test_order_api.py::test_drain_events_publishes_orderfulfilled - ...
4 failed, 8 passed in 0.22s
BUG #4 fixed: 8 passed, 4 failed, as expected.

What changed
order_service.py:83 — one line:


total = sum(line.unitPrice * line.quantity for line in request.lines)
I also removed the now-obsolete # BUG #4 comment since the defect it described is gone. No other code touched, no test changes.

Verification
test_total_uses_quantity now passes (returns 35.0).
No regressions — everything green from BUG #1/#2 still passes.
Remaining (4 failures)
test_cancel_restores_inventory, test_cancel_is_idempotent → BUG #3 (cancel doesn't restore reserved inventory: stuck at 6, should return to 10)
test_drain_events_fulfills_order, test_drain_events_publishes_orderfulfilled → bonus (drain unimplemented → 500)
Next up is BUG #3 (cancel restore) — the last of the four core bugs. Want me to review it for your approval?

order_service.py#82-93
Lets review the rest of the bugs. provide the fix for review. Do not make any code changes or add any new tests.
Let me re-read the current cancel logic and the fulfillment processor to give precise fixes.

Read order_service.py (lines 20-49)
Read order_service.py (lines 96-125)
Here's the review of the two remaining bugs. No code changed, no tests added.

BUG #3 — Cancellation doesn't restore reserved inventory
Root cause
cancel_order, order_service.py:103-114 flips status to Cancelled and persists the order, but never reverses the reservation that create_order applied. So reserved stays elevated and available stays depressed forever. test_cancel_restores_inventory expects available back to 10 / reserved back to 0.

The existing early-return for an already-Cancelled order (line 107-108) already guarantees the restore runs only on the first transition, so double-cancel can't double-restore — that's why test_cancel_is_idempotent will pass without extra guarding.

Proposed change
Insert an inventory-restore loop where the BUG #3 comment is, before flipping status. It mirrors the reservation logic in create_order (aggregate per SKU, then apply):


        # Restore reserved inventory for each line before cancelling. Runs only on the
        # first transition to Cancelled (already-cancelled orders return early above).
        restore: dict[str, int] = {}
        for line in order["lines"]:
            restore[line["sku"]] = restore.get(line["sku"], 0) + line["quantity"]

        for sku, quantity in restore.items():
            item = self.inventory.read_item(sku)
            if item is not None:
                item["available"] += quantity
                item["reserved"] -= quantity
                self.inventory.replace_item(item)

        order["status"] = "Cancelled"
        stored_order = self.orders.replace_item(order)
        self.queue.send_message(json.dumps({"type": "OrderCancelled", "orderId": order_id}))
        return ServiceResult(200, stored_order)
Notes
order["lines"] here are plain dicts (the order was round-tripped through model_dump() / Cosmos storage), so it's line["sku"] / line["quantity"], not attribute access — different from create_order, which works on the pydantic request.lines.
The if item is not None guard is defensive; seeded SKUs always exist, but it avoids a crash if inventory data were ever inconsistent.
Per-SKU aggregation keeps it symmetric with the reservation path (handles an order that listed the same SKU on multiple lines).
Expected after applying: both cancel tests pass → 10 passed, 2 failed (only the bonus remaining).

Bonus — FulfillmentProcessor.drain() unimplemented (HTTP 500)
Root cause
drain(), order_service.py:25-26 raises NotImplementedError; drain_events (line 122) has no guard, so it surfaces as a 500. The two @pytest.mark.bonus tests want draining to fulfill placed orders and publish an OrderFulfilled event.

Design constraint
SimulatedQueue (queue.py) has no receive/dequeue — only send_message, messages, count. So drain must scan self.queue.messages, filter for OrderPlaced, and dedupe via the already-provided self._processed_order_ids set (it can't pop). The queue also accumulates OrderFulfilled/OrderCancelled, so filtering by type is mandatory.

Proposed change
Replace the raise in drain with:


    def drain(self) -> int:
        processed = 0
        for message in self.queue.messages:
            event = json.loads(message)
            if event.get("type") != "OrderPlaced":
                continue
            order_id = event["orderId"]
            if order_id in self._processed_order_ids:
                continue
            order = self.orders.read_item(order_id)
            if order is None or order["status"] != "Placed":
                self._processed_order_ids.add(order_id)
                continue
            order["status"] = "Fulfilled"
            self.orders.replace_item(order)
            self.queue.send_message(json.dumps({"type": "OrderFulfilled", "orderId": order_id}))
            self._processed_order_ids.add(order_id)
            processed += 1
        return processed
This needs import json inside the processor's module scope — it's already imported at the top of order_service.py:3, so no new import.

Notes / decisions to confirm
Exactly-once: _processed_order_ids guards against re-fulfilling on a second drain — a second call returns 0. (Worth a test, but you asked for no new tests.)
Skip non-Placed orders: an order that was cancelled before draining is marked processed and not fulfilled — prevents resurrecting a cancelled order. The tests don't cover this; it's a defensive choice I'd like you to confirm.
Inventory on fulfillment: I deliberately do not convert reserved→shipped (i.e. decrement reserved) because neither bonus test checks it and the intended semantics are undefined. Flagging in case you want fulfillment to draw down reserved.
Boundary error-handling (per repo conventions): drain_events currently lets exceptions become a 500. Once drain no longer raises, that's moot for the happy path, but a defensive try/except returning a structured error would align with the project's "boundary functions return structured errors" rule. Not required by tests — flagging only.
Expected after both applied: the two bonus tests pass → 12 passed, 0 failed.

Want me to apply BUG #3 only (gets the core suite to 10/10, leaving the explicitly-optional bonus), or BUG #3 + the bonus for a full green run? I'll hold for your go-ahead on either.

LEts do Bug # 3 first and then move to bonus.
Applying BUG #3.

Edit order_service.py
Added 12 lines
Bash Run full suite after BUG #3 fix
IN
cd /Users/khurpas/Downloads/Tests/AI_Coding_test/ai-coding/principal-engineer/python && /tmp/order_venv/bin/python -m pytest -q 2>&1 | tail -8

OUT
E       assert 500 == 200
E        +  where 500 = <Response [500 Internal Server Error]>.status_code

tests/test_order_api.py:147: AssertionError
=========================== short test summary info ============================
FAILED tests/test_order_api.py::test_drain_events_fulfills_order - assert 500...
FAILED tests/test_order_api.py::test_drain_events_publishes_orderfulfilled - ...
2 failed, 10 passed in 0.26s
BUG #3 fixed: 10 passed, 2 failed — all four core bugs are now done.

What changed
cancel_order, order_service.py:110-121 — added a per-SKU inventory-restore loop before the status flip, replacing the BUG #3 comment.

Verification
test_cancel_restores_inventory ✅ — inventory returns to available 10 / reserved 0.
test_cancel_is_idempotent ✅ — the existing already-Cancelled early return means the restore runs only once, so a second cancel doesn't double-restore.
No regressions.
Remaining
Only the 2 @pytest.mark.bonus drain tests (500 → NotImplementedError). Ready to apply the bonus FulfillmentProcessor.drain() implementation I outlined — say go and I'll implement it, then run the full suite expecting 12/12.

order_service.py#51-51
Review create_order in order_service.py. are there any optimizations or edge cases we are missing before this service goes live ? do not make any code changes.
Read order_service.py (lines 52-96)
Here's a production-readiness review of create_order (order_service.py:51-95). No code changed. The tests pass, but "green suite" ≠ "safe to go live." The issues below are ordered by real-world severity.

Correctness / concurrency (the ones that will actually bite)
1. The whole method is a race — no atomicity or isolation.
Reserve is read → check → write across multiple items (lines 70-82), and the idempotency check (58-61) is separate from the create (93). Under concurrent requests this is:

Oversell (TOCTOU): two orders both read available=10, both pass the check, both decrement → available goes negative. Real Cosmos needs optimistic concurrency (ETag / if-match) with retry, or a transactional/stored-proc reservation. The SimulatedCosmosContainer has no ETag support, so this is invisible in tests but real in prod.
Duplicate idempotent orders: two requests with the same key arrive together, both query finds nothing, both create. The idempotency guarantee holds only for sequential retries, not concurrent ones. Needs a unique constraint on idempotencyKey (insert-wins) rather than query-then-create.
2. Partial-failure between the two writes leaves inventory reserved with no order.
Inventory is decremented in the loop (78-82), then the order is created (93). If orders.create_item throws (or the process dies) after reserving, stock is leaked with no order and no compensating action. Same for the multi-item reserve loop itself: if item 2's replace_item fails, item 1 is already decremented — no rollback. This is exactly the saga/compensation the unimplemented FulfillmentProcessor hints at.

3. OrderPlaced publish is not tied to the write.
If send_message (94) fails after the order is persisted, the order exists but no downstream event fires (lost fulfillment). Conversely there's no outbox pattern, so you can't guarantee exactly-once publish. At minimum this needs the transactional-outbox approach or idempotent consumers.

Edge cases / validation
4. Idempotency key is not scoped to the request payload. A replay with the same key but a different body silently returns the original order (60-61) — the client thinks their new order succeeded. Production idempotency should store a fingerprint of the request and return 409 on key-reuse-with-different-body.

5. Idempotency key is unbounded / untyped. Empty string "" is truthy-guarded by is not None so "" would be treated as a real key and could collapse unrelated orders. No length cap either (a client could send a 1MB key). Worth validating shape/length.

6. No cap on line count or quantity. request.lines is unbounded — a request with 100k lines is accepted, and total/reservation loop over all of them. quantity has no upper bound (only > 0). DoS and integer-blowup surface.

7. Money as float. total = sum(unitPrice * quantity) (84) accumulates binary-float error (0.1 * 3 != 0.3). For real money use Decimal or integer minor units. Also no rounding/currency handling, and negative unitPrice is accepted (no unitPrice >= 0 check — a line with negative price lowers the total).

8. SKU-3 (available 0) and any zero-stock SKU reject correctly, but there's no distinction in status code between "unknown SKU" (should be 404/422) and "out of stock" (409) — both return 409 (73/75). Clients can't tell a typo from a stock-out.

Performance / cost
9. Idempotency lookup is a full scan. self.orders.query(lambda o: ...) (59) iterates every order in the container on every keyed request — O(n) and, against real Cosmos, a cross-partition query billing RU per document. Needs idempotencyKey as an indexed/partition key or a dedicated lookup by id.

10. Per-item inventory round-trips. Reserve does one read_item + one replace_item per distinct SKU (71/82) — N+N calls. Fine at this scale; for large orders a batched/transactional read+write reduces round-trips and gives atomicity (see #1).

Observability / ops
11. No logging, metrics, or correlation. No structured log on reservation failure, oversell, or idempotent hit; no request/trace id. In prod you'd want to know oversell-rejection rate and idempotent-replay rate. Per the repo's error rules, boundary functions returning structured errors is good — but there's currently zero telemetry.

12. createdAt is a string, not a timestamp. datetime.now(timezone.utc).isoformat() (91) stores an ISO string; fine for display but not queryable/sortable as a real timestamp, and there's no updatedAt.

My take on what's blocking vs. nice-to-have before go-live:

Blocking: #1 (concurrency/oversell), #2 (partial-failure leak), #3 (event/write coupling), #4 (idempotency payload scoping), #6 (input caps). These are correctness/safety and money-affecting.
Should-fix: #7 (float money), #9 (scan cost), #11 (observability).
Polish: #5, #8, #10, #12.
The common thread is that the simulated dependencies hide the distributed-systems hazards — the logic is correct single-threaded, which is exactly what the test suite exercises. Want me to draft a concrete remediation for any of these (e.g. an ETag-based reserve-with-retry sketch, or an outbox for the event publish)? Happy to, no changes until you say so.

order_service.py#85-92
Lets review one of the key blocking issues - (concurrency/oversell), provide the suggested updates/fix for the same. Do not make code changes yet and explain your reasoning.
I'm in plan mode, so I'll lay out the fix in the plan file rather than editing code, then surface it for your review. Let me first confirm the store's current primitives so the fix is grounded in what actually exists.

Read cosmos.py
I have everything I need — the store is a plain dict with no ETag, no conditional write, and no lock, and FastAPI's sync endpoints run in a threadpool, so concurrent requests genuinely race. Let me write the proposed fix to the plan file.

Edit hi-wondrous-dawn.md
Added 98 lines
Here's the proposed fix for the concurrency/oversell issue — no code changed, reasoning below.

The race, precisely
create_order reserves via read → check → write across separate calls (order_service.py:70-82), and idempotency is a separate query-then-create (58-61 + 93). Neither is atomic. Two concurrent requests both read available=10, both pass the check, both decrement → oversell / negative stock. This is real because SimulatedCosmosContainer._items is a plain dict with no ETag/conditional-write/lock, and FastAPI runs sync endpoints in a threadpool — so it races even single-process, and worse across multiple app instances (the normal Cosmos shape). The suite only passes because it drives requests sequentially.

Recommended fix — Optimistic Concurrency Control (ETag + conditional write + bounded retry)
This is exactly what real Cosmos gives you (_etag + if-match), so I'd model it in the simulated store rather than reach for a lock.

1. cosmos.py — stamp an incrementing _etag on every write; add PreconditionFailedError; give replace_item(item, *, etag=None) a conditional path that raises if the passed etag no longer matches. Existing no-etag callers are unaffected.

2. order_service.py — compare-and-swap reserve with bounded retry:


for sku, quantity in required.items():
    for _ in range(MAX_RESERVE_RETRIES):
        item = self.inventory.read_item(sku)     # captures current _etag
        if item is None:
            return ServiceResult(409, {"detail": f"unknown sku: {sku}"})
        if item["available"] < quantity:
            return ServiceResult(409, {"detail": f"insufficient inventory for sku: {sku}"})
        item["available"] -= quantity
        item["reserved"] += quantity
        try:
            self.inventory.replace_item(item, etag=item["_etag"])
            break
        except PreconditionFailedError:
            continue                              # lost the CAS; re-read the NEW available & retry
    else:
        return ServiceResult(409, {"detail": f"could not reserve sku: {sku} (contention)"})
Why it's correct: the conditional write fails if anyone mutated the item since we read it, forcing the loser to re-read the updated available and re-check — oversell becomes impossible. Retries are bounded so a hot SKU can't spin forever; exhaustion returns 409 rather than overselling.

3. Idempotency race (same root cause): replace query-then-create with insert-wins — use the idempotency key as the order's deterministic id, let the second create_item raise "already exists," and on that error read+return the existing order. That makes creation atomic instead of check-then-act.

Important caveat — this does not solve multi-item atomicity
OCC secures each single item, but a multi-line order writes several SKUs separately. Cosmos transactional batches are single-partition only, so SKUs in different partitions can't be reserved atomically. If SKU-B fails after SKU-A succeeded, SKU-A is left reserved → you need a compensation/saga (release already-reserved items on failure — reusing the restore logic cancel_order now has). That's the natural follow-up and ties into blocking issue #2.

The stopgap I'm not recommending alone
A threading.Lock around the critical section is ~3 lines and fixes the in-process threadpool race — but is useless across multiple instances, which is the normal deployment. Only acceptable as a short-term single-instance mitigation.

Verification
Existing suite stays green (the etag=None default path is unchanged). To actually prove the fix, add (with your approval) a threaded test: N concurrent orders against a SKU that can only satisfy some — assert available never goes negative and reserved equals units actually sold. That test oversells without the fix and returns 409s for the excess with it.

The full write-up is in the plan file. Let me know if you'd like me to proceed with the OCC implementation, start with the interim lock, or fold in the multi-item compensation as part of the same change.

Claude’s Plan hi-wondrous-dawn.md
Stayed in plan mode