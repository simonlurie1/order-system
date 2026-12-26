#!/bin/sh
# Creates the topics from the spec. Safe to run again: existing topics are skipped.
set -eu

kafka_topics() {
  /opt/kafka/bin/kafka-topics.sh --bootstrap-server kafka:29092 "$@"
}

existing="$(kafka_topics --list)"

create_topic() {
  if echo "$existing" | grep -qxF "$1"; then
    echo "Topic $1 already exists"
  else
    kafka_topics --create --topic "$1" --partitions "$2" --replication-factor 1
  fi
}

for topic in order.placed inventory.reserved inventory.rejected delivery.started; do
  create_topic "$topic" 3      # Up to three consumers of a group can share the work.
  create_topic "$topic.dlq" 1  # Failed messages, waiting for a person to look at them.
done
