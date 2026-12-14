---
description: Decide whether this .NET starter fits your application and prepare to run it locally.
---
# Is this starter for you?

Use Boring .NET Starter when one team or several teams need to build a business application with a shared release cycle. You get an HTTP API and a background Worker. Each business module owns its data and publishes events for other modules to consume.

The first walkthrough uses `Acme.Shop`, a new solution with the sample Orders module. You'll run it locally, create an order, then follow the request through Aspire and into the code.

## Why boring?

The template makes choices that would otherwise come up on every project. It uses Microsoft libraries first, EF Core with one SQL schema per module, Service Bus for cross-module events and Aspire to start the application and its dependencies together. Architecture tests catch accidental references between modules.

These choices have costs. Even a small feature runs alongside a database and a broker. If you need a tiny standalone API, independent releases for each service or a deployment target other than Azure, a smaller template or a different architecture may suit you better.

## Prepare your machine

You need Git, the .NET 11 SDK and a running [Aspire-compatible container runtime](https://aspire.dev/get-started/prerequisites/). The first run downloads container images. You can complete the walkthrough without an Azure subscription or GitHub account.

```sh
git --version
dotnet --list-sdks
```

Check for an `11.0` SDK. On Windows you can use WSLc. In a WSL shell, use Docker Engine or another Linux container runtime. The generated solution includes a pinned Aspire CLI.

## Follow the walkthrough

1. [Create and run Acme.Shop](quickstart.md). Aspire starts SQL, Service Bus and the workflow emulator.
2. [Place your first order](first-order.md). Call the protected API and find the request in the dashboard.
3. [Explore the solution](explore.md). Find the code that handled your order and decide where to add your own feature.

The walkthrough uses the [default options](../reference/template-options.md#solution-options). Keep Orders enabled until you've finished it.
