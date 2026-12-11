#!/usr/bin/env bash
# Prueba de humo del stack completo levantado con `docker compose up`.
#
# Recorre el flujo principal del MVP a través del Nginx del frontend (que reenvía /api al API
# Gateway): registro, login, médicos y franjas disponibles, reserva, reprogramación, confirmación y
# cancelación de un turno, las funciones de administración (con las cuentas de demostración) y las
# notificaciones que Notifications crea al consumir los eventos por Redis Streams.
#
# Uso:  scripts/smoke-test.sh
# Variables opcionales:
#   BASE_URL     URL del frontend / punto de entrada (por defecto http://localhost:3000)
#   WAIT_SECONDS espera máxima por servicio al arrancar (por defecto 240)
#   DEMO_USERS_PASSWORD  contraseña de las cuentas de demostración (si no se define, se lee del .env)
# Requiere: curl, jq y `date` de GNU. Los datos de demostración (Seed__DemoData) deben estar activos, como en el compose.

set -u

# La contraseña de las cuentas de demostración sale del entorno o, si no, del .env del repositorio
if [ -z "${DEMO_USERS_PASSWORD:-}" ]; then
  env_file="$(cd "$(dirname "$0")/.." && pwd)/.env"
  [ -f "$env_file" ] && DEMO_USERS_PASSWORD="$(grep -E '^DEMO_USERS_PASSWORD=' "$env_file" | head -1 | cut -d= -f2-)"
fi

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

# login <email> <contraseña>: deja el código HTTP en $status y el token en $login_token.
# El gateway limita /auth/login a 5 por minuto por IP: si responde 429, espera y reintenta (hasta 3 veces).
login() {
  local tries=0
  while :; do
    request POST /auth/login "" "{\"email\":\"$1\",\"password\":\"$2\"}"
    [ "$status" != "429" ] && break
    tries=$((tries + 1))
    [ "$tries" -ge 3 ] && break
    echo "  (el limitador de login respondió 429; espero 65 s y reintento)"
    sleep 65
  done
  login_token="$(body | jq -r '.accessToken // empty')"
}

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

login "$email" "$password"
check "POST /auth/login -> 200" 200 "$status"
token="$login_token"
[ -n "$token" ] && pass "se recibió un accessToken" || fail "no se recibió accessToken"

request GET /auth/me "$token"
check "GET /auth/me -> 200" 200 "$status"
patient_id="$(body | jq -r '.id // empty')"

request GET /auth/me ""
check "GET /auth/me sin token -> 401" 401 "$status"

echo "== 3. Datos de demostración, médicos y franjas"
request GET /healthcenters
check "GET /healthcenters -> 200" 200 "$status"
check "el centro de demostración está cargado" true "$(body | jq -r --arg id "$HEALTH_CENTER_NORTE" 'any(.[]; .id == $id)')"

request GET "/doctors?specialty=2" "$token"
check "GET /doctors?specialty=2 -> 200" 200 "$status"
check "la cardióloga de demostración figura en el listado" true "$(body | jq -r --arg id "$DOCTOR_CARDIOLOGY" 'any(.[]; .id == $id)')"

request GET /doctors ""
check "GET /doctors sin token -> 401" 401 "$status"

# Próximo martes dentro de 1 a 3 semanas (la cardióloga atiende martes y jueves por la mañana)
appointment_date=""
for offset in $(seq 8 14); do
  [ "$(date -d "+$offset days" +%u)" = "2" ] && appointment_date="$(date -d "+$offset days" +%Y-%m-%d)" && break
done
request GET "/appointments/available-slots?doctorId=$DOCTOR_CARDIOLOGY&healthCenterId=$HEALTH_CENTER_NORTE&date=$appointment_date" "$token"
check "GET available-slots -> 200" 200 "$status"
slot_count="$(body | jq -r 'length')"
[ "${slot_count:-0}" -ge 2 ] && pass "hay franjas libres el $appointment_date ($slot_count)" || fail "no hay franjas libres el $appointment_date"

# pick_slot <excluir-hora>: una franja libre al azar (así se puede repetir la prueba sobre el mismo stack)
pick_slot() {
  request GET "/appointments/available-slots?doctorId=$DOCTOR_CARDIOLOGY&healthCenterId=$HEALTH_CENTER_NORTE&date=$appointment_date" "$token"
  body | jq -r --arg skip "${1:-}" '[.[] | select(.startTime != $skip) | .startTime] | .[length * ('"$RANDOM"' % 100 / 100) | floor]'
}

echo "== 4. Reserva, reprogramación y reglas de negocio"
slot="$(pick_slot)"
request POST /appointments "$token" "{\"patientName\":\"Smoke Test\",\"patientDocumentNumber\":\"$doc\",\"doctorId\":\"$DOCTOR_CARDIOLOGY\",\"healthCenterId\":\"$HEALTH_CENTER_NORTE\",\"specialty\":2,\"scheduledDate\":\"${appointment_date}T00:00:00\",\"startTime\":\"$slot:00\",\"attentionType\":0}"
check "POST /appointments (franja $slot) -> 201" 201 "$status"
appointment_id="$(body | jq -r '.id // empty')"
check "el paciente del turno es el usuario autenticado" "$patient_id" "$(body | jq -r '.patientId // empty')"

request POST /appointments "$token" "{\"patientName\":\"Smoke Test\",\"patientDocumentNumber\":\"$doc\",\"doctorId\":\"$DOCTOR_CARDIOLOGY\",\"healthCenterId\":\"$HEALTH_CENTER_NORTE\",\"specialty\":2,\"scheduledDate\":\"${appointment_date}T00:00:00\",\"startTime\":\"$slot:00\",\"attentionType\":0}"
check "reservar la misma franja otra vez -> 409" 409 "$status"

request POST /appointments "$token" "{\"patientName\":\"Smoke Test\",\"patientDocumentNumber\":\"$doc\",\"doctorId\":\"$DOCTOR_CARDIOLOGY\",\"healthCenterId\":\"$HEALTH_CENTER_NORTE\",\"specialty\":2,\"scheduledDate\":\"${appointment_date}T00:00:00\",\"startTime\":\"03:00:00\",\"attentionType\":0}"
check "reservar a las 03:00 (fuera del horario del médico) -> 400" 400 "$status"

request GET "/appointments/$appointment_id" "$token"
check "GET /appointments/{id} (propio) -> 200" 200 "$status"

request GET /appointments/patient/me "$token"
check "GET /appointments/patient/me -> 200" 200 "$status"
check "el turno figura en la lista del paciente" true "$(body | jq -r --arg id "$appointment_id" 'any(.[]; .id == $id)')"

new_slot="$(pick_slot "$slot")"
request POST "/appointments/$appointment_id/reschedule" "$token" "{\"newDate\":\"${appointment_date}T00:00:00\",\"newStartTime\":\"$new_slot:00\"}"
check "POST reschedule a $new_slot -> 200" 200 "$status"
check "el turno queda Rescheduled" Rescheduled "$(body | jq -r '.status')"

echo "== 5. Aislamiento entre usuarios y roles"
other_email="smoke.other.${run_id}@example.com"
other_doc="$(printf '%08d' $(( (RANDOM * 32768 + RANDOM) % 100000000 )))"
request POST /auth/register "" "{\"firstName\":\"Otro\",\"lastName\":\"Usuario\",\"email\":\"$other_email\",\"documentNumber\":\"$other_doc\",\"documentType\":0,\"password\":\"$password\",\"confirmPassword\":\"$password\"}"
login "$other_email" "$password"
other_token="$login_token"
request GET "/appointments/$appointment_id" "$other_token"
check "otro usuario no ve el turno (404)" 404 "$status"
request POST "/appointments/$appointment_id/cancel" "$other_token" '{"reason":"intruso"}'
check "otro usuario no puede cancelarlo (404)" 404 "$status"
request GET /admin/appointments/health-centers "$token"
check "un ciudadano no accede a la administración (403)" 403 "$status"

if [ -z "${DEMO_USERS_PASSWORD:-}" ]; then
  fail "falta DEMO_USERS_PASSWORD (variable de entorno o .env) para probar las cuentas de demostración"
else
  login "staff.demo@example.com" "$DEMO_USERS_PASSWORD"
  check "login del personal de demostración -> 200" 200 "$status"
  staff_token="$login_token"
  login "admin.demo@example.com" "$DEMO_USERS_PASSWORD"
  check "login del administrador de demostración -> 200" 200 "$status"
  admin_token="$login_token"

  echo "== 6. Personal y administración"
  request GET "/admin/appointments?patientId=$patient_id" "$staff_token"
  check "el personal busca los turnos del paciente -> 200" 200 "$status"
  check "la búsqueda encuentra el turno" true "$(body | jq -r --arg id "$appointment_id" 'any(.items[]; .id == $id)')"
  request GET "/admin/appointments?patientId=$patient_id" "$token"
  check "un ciudadano no puede buscar turnos de otros (403)" 403 "$status"
  request POST "/admin/appointments/$appointment_id/complete" "$staff_token" '{}'
  check "completar un turno futuro -> 400" 400 "$status"
  request POST "/admin/appointments/$appointment_id/no-show" "$staff_token"
  check "marcar ausencia antes de la hora -> 400" 400 "$status"
  request GET /admin/appointments/health-centers "$staff_token"
  check "el personal no administra el catálogo (403)" 403 "$status"

  # El administrador crea un centro, un médico y su horario; el paciente ve las franjas y reserva.
  center_code="SMK-$run_id"
  request POST /admin/appointments/health-centers "$admin_token" "{\"name\":\"Centro Smoke $run_id\",\"code\":\"$center_code\",\"address\":\"Calle 1\",\"city\":\"Córdoba\",\"province\":\"Córdoba\",\"specialties\":[0]}"
  check "el administrador crea un centro de salud -> 201" 201 "$status"
  new_center="$(body | jq -r '.id // empty')"
  request POST /admin/appointments/doctors "$admin_token" "{\"firstName\":\"Smoke\",\"lastName\":\"Doctor\",\"licenseNumber\":\"SMK-$run_id\",\"primarySpecialty\":0,\"defaultAppointmentDuration\":30,\"healthCenterIds\":[\"$new_center\"]}"
  check "el administrador crea un médico -> 201" 201 "$status"
  new_doctor="$(body | jq -r '.id // empty')"
  weekday_number="$(date -d "$appointment_date" +%w)"  # 0 = domingo, igual que DayOfWeek
  request POST "/admin/appointments/doctors/$new_doctor/schedules" "$admin_token" "{\"healthCenterId\":\"$new_center\",\"dayOfWeek\":$weekday_number,\"startTime\":\"15:00:00\",\"endTime\":\"17:00:00\"}"
  check "el administrador agrega un horario (día $weekday_number, 15-17, sin superponerse con el turno de cardiología) -> 201" 201 "$status"

  request GET "/appointments/available-slots?doctorId=$new_doctor&healthCenterId=$new_center&date=$appointment_date" "$token"
  check "el paciente ve 4 franjas del médico nuevo" 4 "$(body | jq -r 'length')"
  request POST /appointments "$token" "{\"patientName\":\"Smoke Test\",\"patientDocumentNumber\":\"$doc\",\"doctorId\":\"$new_doctor\",\"healthCenterId\":\"$new_center\",\"specialty\":0,\"scheduledDate\":\"${appointment_date}T00:00:00\",\"startTime\":\"16:30:00\",\"attentionType\":0}"
  check "el paciente reserva con el médico creado por el administrador -> 201" 201 "$status"
  second_appointment="$(body | jq -r '.id // empty')"
  request POST /admin/appointments/doctors/$new_doctor/deactivate "$admin_token"
  request GET "/appointments/available-slots?doctorId=$new_doctor&healthCenterId=$new_center&date=$appointment_date" "$token"
  check "un médico desactivado no ofrece franjas" 0 "$(body | jq -r 'length')"
fi

echo "== 6b. Confirmación, cancelación y notificaciones por eventos (Redis Streams -> Notifications)"
request POST "/appointments/$appointment_id/confirm" "$token"
check "POST confirm (turno reprogramado) -> 200" 200 "$status"
request POST "/appointments/$appointment_id/cancel" "$token" '{"reason":"prueba de humo"}'
check "POST cancel -> 200" 200 "$status"

# Eventos del primer turno: agendado, reprogramado, confirmado y cancelado; más el agendado del segundo, si se creó
expected_notifications=4
[ -n "${second_appointment:-}" ] && expected_notifications=5
if wait_for_notifications "$token" "$expected_notifications"; then
  pass "llegaron las $expected_notifications notificaciones"
  expected_titles="Turno agendado|Turno cancelado|Turno confirmado|Turno reprogramado"
  [ -n "${second_appointment:-}" ] && expected_titles="Turno agendado|Turno agendado|Turno cancelado|Turno confirmado|Turno reprogramado"
  check "títulos" "$expected_titles" "$(body | jq -r '[.items[].title] | sort | join("|")')"
else
  fail "no llegaron las $expected_notifications notificaciones en 60 s"
fi

request GET /notifications/unread-count "$token"
check "no leídas = $expected_notifications" "$expected_notifications" "$(body | jq -r '.count // empty')"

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
