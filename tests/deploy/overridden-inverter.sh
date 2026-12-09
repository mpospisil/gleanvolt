#!/bin/bash
# Run: bash tests/deploy/overridden-inverter.sh (no other tooling; it reads the function out of _lib.sh).
# Tests overridden_inverter from deploy/_lib.sh: reads pv-system.json on stdin, prints "driver|host|topology".
set -u
source_lib() { eval "$(sed -n '/^overridden_inverter()/,/^}/p' "$(dirname "$0")/../../deploy/_lib.sh")"; }
source_lib
fail=0
check() { local got; got=$(printf '%s' "$2" | overridden_inverter); if [ "$got" = "$3" ]; then echo "ok   $1"; else echo "FAIL $1: got '$got', want '$3'"; fail=1; fi; }
check "huawei saved by the wizard" '{
  "Pv": {
    "Name": "Home",
    "Inverter": {
      "Driver": "huawei",
      "Topology": "emma",
      "Host": "192.168.1.20",
      "UnmeteredGridPhase": ""
    }
  }
}' "huawei|192.168.1.20|emma"
check "host only" '{ "Pv": { "Inverter": { "Host": "192.168.2.10", "Port": "502" } } }' "|192.168.2.10|"
check "no inverter section" '{ "Pv": { "Name": "Home" } }' "||"
check "an empty file" '' "||"

# The fields as deploy_stack reads them: an empty driver must not shift the host into its place.
IFS='|' read -r d h t <<< "$(printf '%s' '{ "Pv": { "Inverter": { "Host": "192.168.2.10" } } }' | overridden_inverter)"
if [ "$d" = "" ] && [ "$h" = "192.168.2.10" ]; then echo "ok   read keeps the empty driver"; else echo "FAIL read: driver '$d' host '$h'"; fail=1; fi
exit $fail
