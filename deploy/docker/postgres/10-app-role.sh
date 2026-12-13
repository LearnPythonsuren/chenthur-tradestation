#!/bin/sh
# Runs once, when the PostgreSQL volume is first initialised. Creates the application's own
# login role and database so the services never connect as the superuser.
set -eu
: "${APP_DB_PASSWORD:?APP_DB_PASSWORD must be set}"
APP_DB_USER="${APP_DB_USER:-tradestation}"
APP_DB_NAME="${APP_DB_NAME:-tradestation}"

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres \
     -v app_user="$APP_DB_USER" -v app_password="$APP_DB_PASSWORD" -v app_db="$APP_DB_NAME" <<'SQL'
CREATE ROLE :"app_user" LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD :'app_password';
CREATE DATABASE :"app_db" OWNER :"app_user" ENCODING 'UTF8' TEMPLATE template0;
REVOKE ALL ON DATABASE :"app_db" FROM PUBLIC;
\connect :"app_db"
ALTER SCHEMA public OWNER TO :"app_user";
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
SQL
