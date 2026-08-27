from dataclasses import dataclass
import json
import math
import re
from typing import Generic, TypeVar
from uuid import uuid4

from app.models import CreateProductRequest, Product, UpdateProductRequest
from app.simulated.blob import SimulatedBlobContainer
from app.simulated.cosmos import SimulatedCosmosContainer
from app.simulated.queue import SimulatedQueue

T = TypeVar("T")


@dataclass(frozen=True)
class ServiceResult(Generic[T]):
    status: int
    value: T | None = None
    error: str | None = None

    @classmethod
    def ok(cls, value: T | None) -> "ServiceResult[T]":
        return cls(status=200, value=value)

    @classmethod
    def created(cls, value: T) -> "ServiceResult[T]":
        return cls(status=201, value=value)

    @classmethod
    def no_content(cls) -> "ServiceResult[T]":
        return cls(status=204)

    @classmethod
    def bad_request(cls, error: str) -> "ServiceResult[T]":
        return cls(status=400, error=error)

    @classmethod
    def not_found(cls, error: str) -> "ServiceResult[T]":
        return cls(status=404, error=error)


class ProductService:
    """Business logic for the product catalog.

    NOTE FOR CANDIDATE: several behaviours in this class are incorrect. The test
    suite documents the expected behaviour. Use your AI agent to locate and fix
    the defects, then implement the bonus image-upload flow.
    """

    def __init__(
        self,
        products: SimulatedCosmosContainer[Product],
        images: SimulatedBlobContainer,
        events: SimulatedQueue,
    ) -> None:
        self._products = products
        self._images = images
        self._events = events
        self._seed()

    def _seed(self) -> None:
        for i in range(1, 13):
            self._products.create_item(
                Product(
                    id=f"demo-{i}",
                    name=f"Demo Product {i}",
                    category="demo",
                    price=10 + i,
                    stock=i,
                )
            )

    def list(self, category: str | None, page: int, page_size: int) -> ServiceResult[list[Product]]:
        if page < 1:
            return ServiceResult.bad_request("page must be at least 1")
        if page_size < 1:
            return ServiceResult.bad_request("page_size must be at least 1")

        all_items = self._products.query(
            lambda p: category is None or p.category.lower() == category.lower()
        )
        def sort_key(product: Product) -> tuple[str, int, str]:
            match = re.match(r"^(.*?)(\d+)$", product.id)
            if match:
                return match.group(1), int(match.group(2)), product.id
            return product.id, -1, product.id

        ordered = sorted(all_items, key=sort_key)
        start = (page - 1) * page_size
        items = ordered[start : start + page_size]

        return ServiceResult.ok(items)

    def get(self, id: str) -> ServiceResult[Product]:
        product = self._products.read_item(id)
        if product is None:
            return ServiceResult.not_found(f"Product '{id}' not found")
        return ServiceResult.ok(product)

    @staticmethod
    def _validate_request(request: CreateProductRequest | UpdateProductRequest) -> str | None:
        if not request.name.strip():
            return "name must not be empty"
        if not request.category.strip():
            return "category must not be empty"
        if not math.isfinite(request.price) or request.price <= 0:
            return "price must be greater than 0"
        if request.stock < 0:
            return "stock must be non-negative"
        return None

    def create(self, request: CreateProductRequest) -> ServiceResult[Product]:
        validation_error = self._validate_request(request)
        if validation_error is not None:
            return ServiceResult.bad_request(validation_error)

        product = Product(
            id=str(uuid4()),
            name=request.name,
            category=request.category,
            price=request.price,
            stock=request.stock,
        )

        created = self._products.create_item(product)
        return ServiceResult.created(created)

    def update(self, id: str, request: UpdateProductRequest) -> ServiceResult[Product]:
        existing = self._products.read_item(id)
        if existing is None:
            return ServiceResult.not_found(f"Product '{id}' not found")

        validation_error = self._validate_request(request)
        if validation_error is not None:
            return ServiceResult.bad_request(validation_error)

        existing.name = request.name
        existing.category = request.category
        existing.price = request.price
        existing.stock = request.stock

        updated = self._products.replace_item(existing)
        return ServiceResult.ok(updated)

    def delete(self, id: str) -> ServiceResult[Product]:
        removed = self._products.delete_item(id)
        if removed:
            return ServiceResult.no_content()
        return ServiceResult.not_found(f"Product '{id}' not found")

    def attach_image(self, id: str, content: bytes, content_type: str) -> ServiceResult[Product]:
        """BONUS: attach an image to a product.

        Expected behaviour: 404 if missing; otherwise upload to blob storage, set
        image_url, persist the product, publish an ImageAdded queue event, and
        return the updated product.
        """
        product = self._products.read_item(id)
        if product is None:
            return ServiceResult.not_found(f"Product '{id}' not found")

        blob_name = id
        image_url = self._images.upload(blob_name, content)
        product.image_url = image_url
        updated = self._products.replace_item(product)
        self._events.send_message(
            json.dumps(
                {
                    "type": "ImageAdded",
                    "productId": updated.id,
                    "imageUrl": updated.image_url,
                }
            )
        )
        return ServiceResult.ok(updated)
