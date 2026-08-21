from __future__ import annotations

from decimal import Decimal

from pydantic import BaseModel, ConfigDict, Field, field_serializer

# Money is kept as Decimal internally for exact arithmetic, but serialized as a
# JSON number so the wire contract stays numeric (pydantic's default emits a
# string to preserve precision, which is not what this API returns).


class InventoryItem(BaseModel):
    sku: str
    available: int
    reserved: int


class OrderLine(BaseModel):
    model_config = ConfigDict(extra="forbid")

    sku: str = Field(..., min_length=1)
    quantity: int = Field(..., gt=0)
    unitPrice: Decimal = Field(..., ge=0)

    @field_serializer("unitPrice")
    def _ser_unit_price(self, value: Decimal) -> float:
        return float(value)


class Order(BaseModel):
    id: str
    idempotencyKey: str | None = None
    status: str
    lines: list[OrderLine]
    total: Decimal
    createdAt: str

    @field_serializer("total")
    def _ser_total(self, value: Decimal) -> float:
        return float(value)


class CreateOrderRequest(BaseModel):
    model_config = ConfigDict(extra="forbid")

    lines: list[OrderLine] = Field(..., min_length=1, max_length=100)
