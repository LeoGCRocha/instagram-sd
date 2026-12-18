# ADR 0006: One trace from the request to the worker, through the outbox and SQS

Status: accepted (2026-12-17)

## Context

Requests, outbox rows, SQS messages and worker handlers are separated by queues and databases, so no ambient context
connects them. The quality bar asks for correlation ids across API, SQS and workers.

## Decision

W3C trace context, with no custom id scheme. `OutboxMessage.Create` stores `Activity.Current.Id` as `trace_parent` in the
same row (all five insert statements write it). The relay starts a `Producer` span from it and sends the span id as the SQS
message attribute `traceparent`. `SqsConsumer` starts a `Consumer` span per message from that attribute (a new trace when
absent, as for raw S3 events), tags it with the queue, and records `instagram.messages.handled` and `.duration`. The API
returns the trace id in `X-Trace-Id`. Logs are JSON console lines carrying trace and span ids.
`AddInstagramTelemetry` registers the `Instagram` ActivitySource and Meter and exports over OTLP only when
`OTEL_EXPORTER_OTLP_ENDPOINT` is set.

## Consequences

- One trace id follows `POST /photos` or a follow through the outbox into the fan-out.
- Without an exporter everything is still produced and costs nothing.
- The S3 event that starts the photo flow has no parent, so that trace starts at the PhotoWorker.
