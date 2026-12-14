---
description: Use Scalar to create and retrieve an order, then follow the requests in Aspire.
---
# Place your first order

Start with [Acme.Shop running locally](quickstart.md#start-aspire). You'll use Scalar, the API explorer included in the application.

## Authorise requests

1. In the Aspire dashboard, open the HTTP endpoint for `api`. Append `/scalar/` to its base URL. The root URL alone may return a 404.
2. In Scalar's **Authentication** section, paste your development token into **Bearer Token**. Paste only the token. Scalar adds the `Bearer` prefix.

If you lost the token, run the [token command](quickstart.md#start-aspire) again in a second terminal from the solution root.

## Create an order

Choose **Orders → Place an order → Test Request**. For `POST /v1/orders`, set the **Idempotency-Key** header to `7d435f7c-a9d3-4acc-8452-91cf5ccdbaf8`. Replace the request body with this JSON.

```json
{
  "customerReference": "local-demo",
  "deliveryAddress": "1 Test Street",
  "lines": [
    { "sku": "SKU-1", "quantity": 2, "unitPrice": 9.5 }
  ]
}
```

Select **Send Request**. Expect **201 Created**, a total of `19` and a new `id`. Copy that ID.

Keep the same key and body if you retry this request. The API can replay the response without creating a second order. Use a fresh key for a different order.

## Read it back

Choose **Get an order → Test Request**. Paste the returned ID into the `id` path parameter for `GET /v1/orders/{id}` and send the request. Expect **200 OK** with the same ID and customer reference.

If you see **401**, check the token and remove any extra prefix or whitespace. For **403**, check that the token grants both `Orders.Write` and `Orders.Read`.

## Find the trace

Return to the Aspire dashboard and open **Traces**. Look for the API's `POST` request containing `orders`. The route may show a version placeholder instead of `v1`. Open the trace to inspect the time spent on the request and its database calls. The subsequent `GET` has a separate trace.

Next, [follow the request through the code](explore.md).
