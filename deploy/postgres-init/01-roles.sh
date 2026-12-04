psql \
  --username "$POSTGRES_USER" \
  --dbname "$POSTGRES_DB" \
  --set ON_ERROR_STOP=1 \
  --set migrator_password="$CHATCRAFT_MIGRATOR_PASSWORD" \
  --set runtime_password="$CHATCRAFT_RUNTIME_PASSWORD" \
  --file /docker-entrypoint-initdb.d/01-roles.sql.in
