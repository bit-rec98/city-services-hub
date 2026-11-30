#!/usr/bin/env bash
# Prueba de humo del stack completo levantado con `docker compose up`.
#
# Recorre el flujo principal del MVP a través del Nginx del frontend (que reenvía /api al API
# Gateway): registro, login, centros de salud de demostración, reserva de un turno, y las
# notificaciones que Notifications crea al consumir los eventos por Redis Streams.
#
# Uso:  scripts/smoke-test.sh
# Variables opcionales:
#   BASE_URL     URL del frontend / punto de entrada (por defecto http://localhost:3000)
#   WAIT_SECONDS espera máxima por servicio al arrancar (por defecto 240)
# Requiere: curl y jq. Los datos de demostración (Seed__DemoData) deben estar activos, como en el compose.

set -u

BASE_URL="${BASE_URL:-http://localhost:3000}"
WAIT_SECONDS="${WAIT_SECONDS:-240}"
API="$BASE_URL/api/v1"

# Identificadores fijos de los datos de demostración (MedicalAppointments.Infrastructure/Data/DemoDataSeeder.cs)
HEALTH_CENTER_NORTE="a1b2c3d4-0001-4000-8000-000000000001"
DOCTOR_CARDIOLOGY="a1b2c3d4-0002-4000-8000-000000000003"

failures=0
body_file="$(mktemp)"
trap 'rm -f "$body_file"' EXIT

pass() { echo "  PASS  $1"; }
fail() { echo "  FAIL  $1"; failures=$((failures + 1)); }

# check <descripción> <esperado> <obtenido>
check() {
  if [ "$2" = "$3" ]; then pass "$1"; else fail "$1 (esperado: $2, obtenido: $3)"; fi
}

# request <método> <ruta> [token] [cuerpo-json]  -> deja el código HTTP en $status y el cuerpo en $body_file
request() {
  local method="$1" path="$2" token="${3:-}" data="${4:-}"
  local args=(-sS -o "$body_file" -w '%{http_code}' -X "$method" -H 'Content-Type: application/json')
  [ -n "$token" ] && args+=(-H "Authorization: Bearer $token")
  [ -n "$data" ] && args+=(-d "$data")
  status="$(curl "${args[@]}" "$API$path" 2>/dev/null || echo 000)"
}

body() { cat "$body_file"; }

wait_for() {
  local name="$1" url="$2" waited=0
  until [ "$(curl -s -o /dev/null -w '%{http_code}' "$url" 2>/dev/null)" = "200" ]; do
    waited=$((waited + 2))
    if [ "$waited" -ge "$WAIT_SECONDS" ]; then fail "$name no respondió 200 en $url tras ${WAIT_SECONDS}s"; return 1; fi
    sleep 2
  done
  pass "$name responde ($url)"
}

# wait_for_notifications <token> <cantidad>  -> espera hasta que haya al menos esa cantidad
wait_for_notifications() {
  local token="$1" expected="$2" tries=0 count=0
  while [ "$tries" -lt 60 ]; do
    request GET "/notifications" "$token"
    count="$(body | jq -r '.items | length' 2>/dev/null || echo 0)"
    [ "${count:-0}" -ge "$expected" ] && return 0
    tries=$((tries + 1)); sleep 1
  done
  return 1
}

echo "== 1. Servicios arriba"
wait_for "Frontend (Nginx)"      "$BASE_URL/" || true
wait_for "API Gateway"           "${GATEWAY_URL:-http://localhost:5000}/health" || true
wait_for "Identity"              "${IDENTITY_URL:-http://localhost:5001}/health" || true
wait_for "Medical Appointments"  "${APPOINTMENTS_URL:-http://localhost:5002}/health" || true
wait_for "Notifications"         "${NOTIFICATIONS_URL:-http://localhost:5003}/health" || true

run_id="$(date +%s)$RANDOM"
email="smoke.${run_id}@example.com"
doc="$(printf '%08d' $(( (RANDOM * 32768 + RANDOM) % 100000000 )))"
password='Smoke-Test1!'

echo "== 2. Registro e inicio de sesión (Identity + Redis)"
request POST /auth/register "" "{\"firstName\":\"Smoke\",\"lastName\":\"Test\",\"email\":\"$email\",\"documentNumber\":\"$doc\",\"documentType\":0,\"password\":\"$password\",\"confirmPassword\":\"$password\"}"
check "POST /auth/register -> 201" 201 "$status"

request POST /auth/login "" "{\"email\":\"$email\",\"password\":\"$password\"}"
check "POST /auth/login -> 200" 200 "$status"
token="$(body | jq -r '.accessToken // empty')"
[ -n "$token" ] && pass "se recibió un accessToken" || fail "no se recibió accessToken"

request GET /auth/me "$token"
check "GET /auth/me -> 200" 200 "$status"
patient_id="$(body | jq -r '.id // empty')"

request GET /auth/me ""
check "GET /auth/me sin token -> 401" 401 "$status"

echo "== 3. Datos de demostración (Medical Appointments)"
request GET /healthcenters
check "GET /healthcenters -> 200" 200 "$status"
check "el centro de demostración está cargado" true "$(body | jq -r --arg id "$HEALTH_CENTER_NORTE" 'any(.[]; .id == $id)')"

echo "== 4. Reserva de un turno"
start_hour=$(( 8 + RANDOM % 10 ))
start_minute=$(( (RANDOM % 4) * 15 ))
appointment_date="$(date -d '+21 days' +%Y-%m-%d)T00:00:00"
request POST /appointments "$token" "{\"patientName\":\"Smoke Test\",\"patientDocumentNumber\":\"$doc\",\"doctorId\":\"$DOCTOR_CARDIOLOGY\",\"healthCenterId\":\"$HEALTH_CENTER_NORTE\",\"specialty\":2,\"scheduledDate\":\"$appointment_date\",\"startTime\":\"$(printf '%02d:%02d:00' "$start_hour" "$start_minute")\",\"attentionType\":0}"
check "POST /appointments -> 201" 201 "$status"
appointment_id="$(body | jq -r '.id // empty')"
check "el paciente del turno es el usuario autenticado" "$patient_id" "$(body | jq -r '.patientId // empty')"

request GET "/appointments/$appointment_id" "$token"
check "GET /appointments/{id} (propio) -> 200" 200 "$status"

request GET /appointments/patient/me "$token"
check "GET /appointments/patient/me -> 200" 200 "$status"
check "el turno figura en la lista del paciente" true "$(body | jq -r --arg id "$appointment_id" 'any(.[]; .id == $id)')"

echo "== 5. Aislamiento entre usuarios"
other_email="smoke.other.${run_id}@example.com"
other_doc="$(printf '%08d' $(( (RANDOM * 32768 + RANDOM) % 100000000 )))"
request POST /auth/register "" "{\"firstName\":\"Otro\",\"lastName\":\"Usuario\",\"email\":\"$other_email\",\"documentNumber\":\"$other_doc\",\"documentType\":0,\"password\":\"$password\",\"confirmPassword\":\"$password\"}"
request POST /auth/login "" "{\"email\":\"$other_email\",\"password\":\"$password\"}"
other_token="$(body | jq -r '.accessToken // empty')"
request GET "/appointments/$appointment_id" "$other_token"
check "otro usuario no ve el turno (404)" 404 "$status"
request POST "/appointments/$appointment_id/cancel" "$other_token" '{"reason":"intruso"}'
check "otro usuario no puede cancelarlo (404)" 404 "$status"

echo "== 6. Notificaciones por eventos (Redis Streams -> Notifications)"
if wait_for_notifications "$token" 1; then
  pass "llegó la notificación del turno agendado"
  check "título de la primera notificación" "Turno agendado" "$(body | jq -r '.items[0].title')"
else
  fail "no llegó la notificación del turno agendado en 60 s"
fi

request POST "/appointments/$appointment_id/confirm" "$token"
check "POST confirm -> 200" 200 "$status"
request POST "/appointments/$appointment_id/cancel" "$token" '{"reason":"prueba de humo"}'
check "POST cancel -> 200" 200 "$status"

if wait_for_notifications "$token" 3; then
  pass "llegaron las 3 notificaciones (agendado, confirmado, cancelado)"
  check "títulos" "Turno agendado|Turno cancelado|Turno confirmado" "$(body | jq -r '[.items[].title] | sort | join("|")')"
else
  fail "no llegaron las 3 notificaciones en 60 s"
fi

request GET /notifications/unread-count "$token"
check "no leídas = 3" 3 "$(body | jq -r '.count // empty')"

request GET /notifications "$other_token"
check "el otro usuario no tiene notificaciones" 0 "$(body | jq -r '.items | length')"

echo "== 7. Frontend"
html="$(curl -s "$BASE_URL/" 2>/dev/null)"
case "$html" in *'id="root"'*) pass "el frontend sirve la aplicación (div#root)";; *) fail "el frontend no devolvió la aplicación";; esac
spa_status="$(curl -s -o /dev/null -w '%{http_code}' "$BASE_URL/appointments" 2>/dev/null)"
check "una ruta de la SPA devuelve index.html (200)" 200 "$spa_status"

echo
if [ "$failures" -eq 0 ]; then
  echo "Prueba de humo correcta."
else
  echo "Prueba de humo FALLIDA: $failures comprobación(es)."
  exit 1
fi
