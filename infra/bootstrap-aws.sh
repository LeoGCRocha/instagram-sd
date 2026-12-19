#!/bin/sh
# Idempotent bootstrap of the S3 bucket and SQS queues used by the system.
# Runs inside the aws-cli container; the endpoint comes from AWS_ENDPOINT_URL.
set -eu

BUCKET=instagram-photos
REGION="${AWS_DEFAULT_REGION:-us-east-1}"
ACCOUNT=000000000000

# Wait for the emulator.
i=0
until aws s3api list-buckets >/dev/null 2>&1; do
  i=$((i + 1))
  [ "$i" -gt 30 ] && { echo "emulator not reachable" >&2; exit 1; }
  sleep 1
done

queue_url() { aws sqs get-queue-url --queue-name "$1" --query QueueUrl --output text; }
queue_arn() { echo "arn:aws:sqs:${REGION}:${ACCOUNT}:$1"; }

# Create each queue with a DLQ (redrive after 5 receives).
# Retention: SQS counts it from the message's ORIGINAL enqueue time, also inside the DLQ. A DLQ that keeps messages as
# long as its source queue would expire them while they sit there, so the DLQ keeps them 14 days (the maximum) and the
# source queue 4 days (the default, stated explicitly).
SOURCE_RETENTION=345600
DLQ_RETENTION=1209600

create_queue() {
  name="$1"
  aws sqs create-queue --queue-name "${name}-dlq" \
    --attributes "{\"MessageRetentionPeriod\":\"${DLQ_RETENTION}\"}" >/dev/null
  aws sqs create-queue --queue-name "$name" --attributes \
    "{\"MessageRetentionPeriod\":\"${SOURCE_RETENTION}\",\"VisibilityTimeout\":\"60\",\"ReceiveMessageWaitTimeSeconds\":\"20\",\"RedrivePolicy\":\"{\\\"deadLetterTargetArn\\\":\\\"$(queue_arn "${name}-dlq")\\\",\\\"maxReceiveCount\\\":\\\"5\\\"}\"}" >/dev/null
}

create_queue photo-uploaded    # raw S3 ObjectCreated events
create_queue feed-aggregator   # PhotoUploaded events published by PhotoWorker
create_queue follow-changed    # FollowChanged events (outbox, relayed by PhotoWorker)
create_queue became-famous     # BecameFamous events (outbox); consumed by flow 04
create_queue became-normal     # BecameNormal events (outbox); consumed by flow 05

# Allow S3 to send to photo-uploaded (matches real AWS behavior).
POLICY="{\"Version\":\"2012-10-17\",\"Statement\":[{\"Effect\":\"Allow\",\"Principal\":{\"Service\":\"s3.amazonaws.com\"},\"Action\":\"sqs:SendMessage\",\"Resource\":\"$(queue_arn photo-uploaded)\",\"Condition\":{\"ArnLike\":{\"aws:SourceArn\":\"arn:aws:s3:::${BUCKET}\"}}}]}"
ESCAPED=$(printf '%s' "$POLICY" | sed 's/"/\\"/g')
aws sqs set-queue-attributes --queue-url "$(queue_url photo-uploaded)" \
  --attributes "{\"Policy\":\"${ESCAPED}\"}"

aws s3api create-bucket --bucket "$BUCKET" >/dev/null 2>&1 || true

# Browser direct upload needs CORS.
aws s3api put-bucket-cors --bucket "$BUCKET" --cors-configuration '{
  "CORSRules": [{
    "AllowedOrigins": ["http://localhost:5173", "http://localhost:3000"],
    "AllowedMethods": ["GET", "PUT", "HEAD"],
    "AllowedHeaders": ["*"],
    "ExposeHeaders": ["ETag"],
    "MaxAgeSeconds": 3000
  }]
}'

# Object created -> photo-uploaded queue (the queue must exist first).
aws s3api put-bucket-notification-configuration --bucket "$BUCKET" \
  --notification-configuration "{\"QueueConfigurations\":[{\"QueueArn\":\"$(queue_arn photo-uploaded)\",\"Events\":[\"s3:ObjectCreated:*\"]}]}"

echo "bootstrap done: bucket=${BUCKET} queues=photo-uploaded,feed-aggregator,follow-changed (+dlq)"
