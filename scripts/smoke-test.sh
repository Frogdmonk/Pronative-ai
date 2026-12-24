#!/usr/bin/env bash
# Smoke test: send a few real requests to the running API and check the answers.
# Usage:  bash scripts/smoke-test.sh            (API must be running)
#         BASE_URL=http://localhost:5080 bash scripts/smoke-test.sh
set -u

BASE_URL="${BASE_URL:-http://localhost:5080}"
failures=0

# check NAME EXPECTED_TEXT curl-args...
# Runs curl, then passes if the response body contains EXPECTED_TEXT.
check() {
  local name="$1" expected="$2"
  shift 2
  local body
  body="$(curl -sS --max-time 10 "$@" 2>&1)"
  if [[ "$body" == *"$expected"* ]]; then
    echo "PASS  $name"
  else
    echo "FAIL  $name"
    echo "      expected to contain: $expected"
    echo "      got: $body"
    failures=$((failures + 1))
  fi
}

check "health endpoint"              "ok"             "$BASE_URL/health"
check "order ORD-1001 is Shipped"    "Shipped"        "$BASE_URL/orders/ORD-1001"
check "order ORD-1002 is Processing" "Processing"     "$BASE_URL/orders/ORD-1002"
check "order ORD-1003 is Delivered"  "Delivered"      "$BASE_URL/orders/ORD-1003"
check "unknown order is reported"    "No order found" "$BASE_URL/orders/ORD-9999"
check "returns policy found"         "Returns:"       -G --data-urlencode "q=How do I return an item?" "$BASE_URL/policy"
check "warranty policy found"        "Warranty:"      -G --data-urlencode "q=What is the warranty?" "$BASE_URL/policy"
# Regression check for the first bug: "cancel" must match the cancellation policy.
check "cancel finds cancellation policy" "Cancellation:" -G --data-urlencode "q=Can I cancel an order?" "$BASE_URL/policy"
# Regression: /policy/compare once broke EVERY endpoint when Azure Search was not configured
# (CI runs without Azure). An empty q is rejected the same way with or without Azure.
check "policy compare endpoint loads" "q is required" -G --data-urlencode "q=" "$BASE_URL/policy/compare"
# Document upload must stay off unless ENABLE_DOCUMENT_UPLOAD=true (CI never sets it).
check "document upload is off by default" "turned off" -X POST "$BASE_URL/documents"

# --- /chat checks: the path the React UI uses (POST with a JSON body) ---
# A fresh session id per run, so earlier runs cannot affect the memory check.
session="smoke-$$-$RANDOM"

check "chat: order status"           "Order ORD-1002 is Processing" \
  -X POST -H "Content-Type: application/json" \
  -d "{\"message\":\"Where is ORD-1002?\",\"sessionId\":\"$session\"}" "$BASE_URL/chat"
check "chat: follow-up remembers the order" "Order ORD-1002 is Processing" \
  -X POST -H "Content-Type: application/json" \
  -d "{\"message\":\"Has my order moved?\",\"sessionId\":\"$session\"}" "$BASE_URL/chat"
check "chat: cancel finds cancellation policy" "Cancellation:" \
  -X POST -H "Content-Type: application/json" \
  -d "{\"message\":\"Can I cancel an order?\",\"sessionId\":\"$session\"}" "$BASE_URL/chat"
check "chat: empty message is rejected" "message is required" \
  -X POST -H "Content-Type: application/json" -d '{"message":""}' "$BASE_URL/chat"
long_message="$(printf 'a%.0s' $(seq 1 1001))"
check "chat: too-long message is rejected" "message is too long" \
  -X POST -H "Content-Type: application/json" -d "{\"message\":\"$long_message\"}" "$BASE_URL/chat"

echo
if [[ "$failures" -eq 0 ]]; then
  echo "All checks passed."
else
  echo "$failures check(s) failed."
  exit 1
fi
