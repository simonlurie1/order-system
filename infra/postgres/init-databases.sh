#!/bin/sh
# Creates one database and one user per service.
# PostgreSQL runs this file only once, when the data volume is empty.
set -eu

create_database() {
  name="$1"
  password="$2"
  psql -v ON_ERROR_STOP=1 -v name="$name" -v password="$password" \
    --username "$POSTGRES_USER" --dbname postgres <<'SQL'
CREATE ROLE :"name" LOGIN PASSWORD :'password';
CREATE DATABASE :"name" OWNER :"name";
-- By default every user may connect to every database. Keep only the owner.
REVOKE CONNECT ON DATABASE :"name" FROM PUBLIC;
SQL
}

create_database auth "$AUTH_DB_PASSWORD"
create_database orders "$ORDERS_DB_PASSWORD"
create_database inventory "$INVENTORY_DB_PASSWORD"
create_database delivery "$DELIVERY_DB_PASSWORD"
create_database notifications "$NOTIFICATIONS_DB_PASSWORD"
