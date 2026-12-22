#!/usr/bin/env bash
set -euo pipefail

BASE_URL="${BASE_URL:-http://localhost:8080}"
NORTHSIDE=00000000-0000-7000-8000-000000000101
EV_BATTERY_CHECK=00000000-0000-7000-8000-000000000504
ALICE_EV=00000000-0000-7000-8000-000000000702
BOB_CAR=00000000-0000-7000-8000-000000000703
RUN_ID="$(date +%s)-$$"

work_dir="$(mktemp -d)"
trap 'rm -rf "$work_dir"' EXIT
body_file="$work_dir/body"
headers_file="$work_dir/headers"

next_tuesday() {
  date -d 'next tuesday' +%F 2>/dev/null || date -v+1d -v+tue +%F
}

request() {
  local method="$1" path="$2" token="${3:-}" body="${4:-}" key="${5:-}"
  local args=(-sS -X "$method" -o "$body_file" -D "$headers_file" -w '%{http_code}')
  [[ -n "$token" ]] && args+=(-H "Authorization: Bearer $token")
  [[ -n "$key" ]] && args+=(-H "Idempotency-Key: $key")
  [[ -n "$body" ]] && args+=(-H 'Content-Type: application/json' -d "$body")
  curl "${args[@]}" "$BASE_URL$path"
}

show_body() {
  [[ -s "$body_file" ]] && cat "$body_file" >&2
  return 0
}

expect_status() {
  local step="$1" expected="$2" actual="$3"
  if [[ "$expected" != "$actual" ]]; then
    echo "FAIL $step: expected $expected, got $actual" >&2
    show_body
    exit 1
  fi
  echo "ok   $step ($actual)" >&2
}

expect_body_contains() {
  local step="$1" fragment="$2"
  if ! grep -q -F "$fragment" "$body_file"; then
    echo "FAIL $step: response body does not contain $fragment" >&2
    show_body
    exit 1
  fi
}

json_string() {
  { grep -o "\"$1\":\"[^\"]*\"" "$body_file" || true; } | head -1 | cut -d'"' -f4
}

issue_token() {
  expect_status "0 token for $1" 200 "$(request POST "/dev/tokens/$1")"
  local token
  token="$(json_string accessToken)"
  [[ -n "$token" ]] || { echo "FAIL 0 token for $1: no accessToken in response" >&2; exit 1; }
  echo "$token"
}

book_ev_check() {
  local token="$1" vehicle="$2" key="$3"
  request POST /appointments "$token" \
    "{\"vehicleId\":\"$vehicle\",\"dealershipId\":\"$NORTHSIDE\",\"serviceTypeId\":\"$EV_BATTERY_CHECK\",\"startTime\":\"$START\"}" \
    "$key"
}

DATE="$(next_tuesday)"

alice_token="$(issue_token alice)"
bob_token="$(issue_token bob)"
advisor_token="$(issue_token advisor-northside)"

expect_status "1 availability on $DATE" 200 \
  "$(request GET "/dealerships/$NORTHSIDE/availability?serviceTypeId=$EV_BATTERY_CHECK&date=$DATE" "$alice_token")"
START="$(json_string startUtc)"
[[ -n "$START" ]] || { echo "FAIL 1 availability on $DATE: no free slot" >&2; exit 1; }

expect_status "1 Alice books $START" 201 "$(book_ev_check "$alice_token" "$ALICE_EV" "alice-$RUN_ID")"
appointment_id="$(json_string id)"
[[ -n "$appointment_id" ]] || { echo "FAIL 1 Alice books $START: no id in response" >&2; exit 1; }
expect_status "1 Alice repeats the booking" 201 "$(book_ev_check "$alice_token" "$ALICE_EV" "alice-$RUN_ID")"
[[ "$(json_string id)" == "$appointment_id" ]] || { echo "FAIL 1 Alice repeats the booking: id changed" >&2; exit 1; }
grep -qi '^Idempotent-Replayed: true' "$headers_file" || { echo "FAIL 1 Alice repeats the booking: missing Idempotent-Replayed header" >&2; exit 1; }

expect_status "2 Bob books Alice's slot" 409 "$(book_ev_check "$bob_token" "$BOB_CAR" "bob-$RUN_ID")"
expect_body_contains "2 Bob books Alice's slot" slot_unavailable

expect_status "3 advisor lists the day" 200 \
  "$(request GET "/appointments?dealershipId=$NORTHSIDE&from=${DATE}T00:00:00-06:00&to=${DATE}T23:59:59-06:00" "$advisor_token")"
expect_body_contains "3 advisor lists the day" "$appointment_id"
expect_status "3 advisor cancels" 200 "$(request POST "/appointments/$appointment_id/cancel" "$advisor_token")"
expect_body_contains "3 advisor cancels" '"status":"Cancelled"'

expect_status "4 Bob books the freed slot" 201 "$(book_ev_check "$bob_token" "$BOB_CAR" "bob-again-$RUN_ID")"
bob_appointment_id="$(json_string id)"
[[ -n "$bob_appointment_id" ]] || { echo "FAIL 4 Bob books the freed slot: no id in response" >&2; exit 1; }
expect_status "4 advisor cancels Bob's booking so reruns find the slot free" 200 "$(request POST "/appointments/$bob_appointment_id/cancel" "$advisor_token")"

echo "Walkthrough passed"
