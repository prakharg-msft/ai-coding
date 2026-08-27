import json

import pytest
from fastapi.testclient import TestClient

from app.main import create_app


def new_client() -> TestClient:
    return TestClient(create_app(), raise_server_exceptions=False)


def test_health_returns_ok():
    client = new_client()
    res = client.get("/health")
    assert res.status_code == 200
    assert res.json() == {"status": "ok"}


def test_list_respects_page_size():
    client = new_client()
    res = client.get("/products?category=demo&page=1&pageSize=5")
    assert res.status_code == 200
    assert len(res.json()) == 5


def test_list_returns_requested_middle_page():
    client = new_client()
    res = client.get("/products?category=demo&page=2&pageSize=5")
    assert res.status_code == 200
    assert [product["id"] for product in res.json()] == [
        "demo-6",
        "demo-7",
        "demo-8",
        "demo-9",
        "demo-10",
    ]


def test_list_returns_remainder_on_last_page():
    client = new_client()
    res = client.get("/products?category=demo&page=3&pageSize=5")
    assert res.status_code == 200
    assert len(res.json()) == 2


def test_list_without_category_is_still_paginated():
    client = new_client()
    created = client.post(
        "/products",
        json={"name": "Keyboard", "category": "peripherals", "price": 49.99, "stock": 7},
    )
    assert created.status_code == 201

    res = client.get("/products?page=1&pageSize=10")
    assert res.status_code == 200
    assert len(res.json()) == 10


def test_list_category_filter_is_case_insensitive():
    client = new_client()
    res = client.get("/products?category=DEMO&page=1&pageSize=20")
    assert res.status_code == 200
    assert len(res.json()) == 12
    assert all(product["category"] == "demo" for product in res.json())


def test_list_rejects_zero_page():
    client = new_client()
    res = client.get("/products?category=demo&page=0&pageSize=5")
    assert res.status_code == 400


def test_list_rejects_zero_page_size():
    client = new_client()
    res = client.get("/products?category=demo&page=1&pageSize=0")
    assert res.status_code == 400


def test_list_page_beyond_results_returns_empty_list():
    client = new_client()
    res = client.get("/products?category=demo&page=4&pageSize=5")
    assert res.status_code == 200
    assert res.json() == []


def test_create_assigns_non_empty_id_and_is_retrievable():
    client = new_client()
    res = client.post(
        "/products",
        json={"name": "Keyboard", "category": "peripherals", "price": 49.99, "stock": 7},
    )
    assert res.status_code == 201
    created = res.json()
    assert created["id"].strip()

    get = client.get(f"/products/{created['id']}")
    assert get.status_code == 200
    assert get.json()["name"] == "Keyboard"


def test_create_returns_location_header():
    client = new_client()
    res = client.post(
        "/products",
        json={"name": "Keyboard", "category": "peripherals", "price": 49.99, "stock": 7},
    )
    assert res.status_code == 201
    assert res.headers["location"] == f"/products/{res.json()['id']}"


def test_create_assigns_unique_ids():
    client = new_client()
    payload = {"name": "Keyboard", "category": "peripherals", "price": 49.99, "stock": 7}
    first = client.post("/products", json=payload)
    second = client.post("/products", json=payload)
    assert first.status_code == 201
    assert second.status_code == 201
    assert first.json()["id"] != second.json()["id"]


def test_create_rejects_empty_name():
    client = new_client()
    res = client.post(
        "/products",
        json={"name": "   ", "category": "demo", "price": 10, "stock": 1},
    )
    assert res.status_code == 400


def test_create_rejects_empty_category():
    client = new_client()
    res = client.post(
        "/products",
        json={"name": "Unnamed category", "category": " ", "price": 10, "stock": 1},
    )
    assert res.status_code == 400


def test_create_rejects_negative_stock():
    client = new_client()
    res = client.post(
        "/products",
        json={"name": "Invalid stock", "category": "demo", "price": 10, "stock": -1},
    )
    assert res.status_code == 400


def test_create_rejects_zero_price():
    client = new_client()
    res = client.post(
        "/products",
        json={"name": "Freebie", "category": "demo", "price": 0, "stock": 1},
    )
    assert res.status_code == 400


def test_create_rejects_negative_price():
    client = new_client()
    res = client.post(
        "/products",
        json={"name": "Negative", "category": "demo", "price": -5, "stock": 1},
    )
    assert res.status_code == 400


def test_create_response_contains_expected_product_fields():
    client = new_client()
    res = client.post(
        "/products",
        json={"name": "Keyboard", "category": "peripherals", "price": 49.99, "stock": 7},
    )
    assert res.status_code == 201
    assert set(res.json()) == {"id", "name", "category", "price", "stock", "image_url"}


def test_get_missing_returns_404():
    client = new_client()
    res = client.get("/products/does-not-exist")
    assert res.status_code == 404


def test_not_found_response_contains_error_body():
    client = new_client()
    res = client.get("/products/does-not-exist")
    assert res.status_code == 404
    assert res.json()["error"]


def test_update_existing_product():
    client = new_client()
    res = client.put(
        "/products/demo-1",
        json={"name": "Updated", "category": "new", "price": 25, "stock": 3},
    )
    assert res.status_code == 200
    assert res.json() == {
        "id": "demo-1",
        "name": "Updated",
        "category": "new",
        "price": 25,
        "stock": 3,
        "image_url": None,
    }


def test_update_missing_product_returns_404():
    client = new_client()
    res = client.put(
        "/products/missing",
        json={"name": "Updated", "category": "new", "price": 25, "stock": 3},
    )
    assert res.status_code == 404


@pytest.mark.parametrize(
    "payload",
    [
        {"name": "Updated", "category": "new", "price": 0, "stock": 3},
        {"name": " ", "category": "new", "price": 25, "stock": 3},
        {"name": "Updated", "category": "new", "price": 25, "stock": -1},
    ],
)
def test_update_rejects_invalid_values(payload):
    client = new_client()
    res = client.put("/products/demo-1", json=payload)
    assert res.status_code == 400


def test_update_preserves_product_id_and_image_url():
    client = new_client()
    upload = client.post(
        "/products/demo-1/image",
        content=bytes([1, 2, 3]),
        headers={"content-type": "image/png"},
    )
    assert upload.status_code == 200
    image_url = upload.json()["image_url"]

    update = client.put(
        "/products/demo-1",
        json={"name": "Updated", "category": "new", "price": 25, "stock": 3},
    )
    assert update.status_code == 200
    assert update.json()["id"] == "demo-1"
    assert update.json()["image_url"] == image_url


def test_delete_then_get_returns_404():
    client = new_client()
    delete = client.delete("/products/demo-1")
    assert delete.status_code == 204

    get = client.get("/products/demo-1")
    assert get.status_code == 404


def test_delete_missing_product_returns_404():
    client = new_client()
    res = client.delete("/products/missing")
    assert res.status_code == 404


def test_list_filters_by_category():
    client = new_client()
    res = client.get("/products?category=nonexistent&page=1&pageSize=10")
    assert res.status_code == 200
    assert res.json() == []


@pytest.mark.bonus
def test_bonus_upload_image_publishes_expected_event():
    client = new_client()
    upload = client.post(
        "/products/demo-2/image",
        content=bytes([1, 2, 3, 4]),
        headers={"content-type": "image/png"},
    )
    assert upload.status_code == 200
    product = upload.json()

    messages = [json.loads(message) for message in client.app.state.events.messages]
    assert len(messages) == 1
    assert messages[0]["type"] == "ImageAdded"
    assert messages[0]["productId"] == "demo-2"
    assert messages[0]["imageUrl"] == product["image_url"]


@pytest.mark.bonus
def test_bonus_upload_image_increments_blob_count():
    client = new_client()
    assert client.app.state.images.count == 0

    upload = client.post(
        "/products/demo-2/image",
        content=bytes([1, 2, 3, 4]),
        headers={"content-type": "image/png"},
    )
    assert upload.status_code == 200
    assert client.app.state.images.count == 1


@pytest.mark.bonus
def test_bonus_upload_image_sets_url_and_publishes_event():
    client = new_client()
    upload = client.post(
        "/products/demo-2/image",
        content=bytes([1, 2, 3, 4]),
        headers={"content-type": "image/png"},
    )
    assert upload.status_code == 200

    product = upload.json()
    assert product["image_url"]

    get = client.get("/products/demo-2")
    assert get.status_code == 200
    assert get.json()["image_url"] == product["image_url"]


@pytest.mark.bonus
def test_bonus_upload_image_does_not_create_blob_for_missing_product():
    client = new_client()
    assert client.app.state.images.count == 0

    upload = client.post(
        "/products/missing/image",
        content=bytes([9]),
        headers={"content-type": "image/png"},
    )
    assert upload.status_code == 404
    assert client.app.state.images.count == 0


@pytest.mark.bonus
def test_bonus_upload_image_for_missing_product_returns_404():
    client = new_client()
    upload = client.post(
        "/products/missing/image",
        content=bytes([9]),
        headers={"content-type": "image/png"},
    )
    assert upload.status_code == 404
