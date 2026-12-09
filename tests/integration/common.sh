# Shared helpers for the integration scripts. Source it; do not run it.
# Every server here is a throwaway container with a local test password.
TEST_USER=admin
TEST_PASS=integration-test-only

wait_json() { # $1 base URL. 12.x answers HTML with 200 while starting, so wait for JSON.
  for _ in $(seq 150); do curl -s "$1/System/Info/Public" | grep -q '"Version"' && return 0; sleep 2; done
  echo "server at $1 did not start" >&2; return 1
}

setup_wizard() { # $1 base URL
  curl -s -XPOST "$1/Startup/Configuration" -H 'Content-Type: application/json' \
    -d '{"UICulture":"en-US","MetadataCountryCode":"AU","PreferredMetadataLanguage":"en"}' -o /dev/null
  curl -s "$1/Startup/User" -o /dev/null
  curl -s -XPOST "$1/Startup/User" -H 'Content-Type: application/json' \
    -d "{\"Name\":\"$TEST_USER\",\"Password\":\"$TEST_PASS\"}" -o /dev/null
  curl -s -XPOST "$1/Startup/Complete" -o /dev/null
}

token() { # $1 base URL -> prints an access token for the test admin
  curl -s -XPOST "$1/Users/AuthenticateByName" -H 'Content-Type: application/json' \
    -H 'Authorization: MediaBrowser Client="it", Device="it", DeviceId="integration", Version="1"' \
    -d "{\"Username\":\"$TEST_USER\",\"Pw\":\"$TEST_PASS\"}" | python3 -c 'import sys,json;print(json.load(sys.stdin)["AccessToken"])'
}

task_id() { # $1 base URL, $2 auth header, $3 task key
  curl -s "$1/ScheduledTasks" -H "$2" | python3 -c "import sys,json;print([t['Id'] for t in json.load(sys.stdin) if t['Key']=='$3'][0])"
}

run_task() { # $1 base URL, $2 auth header, $3 task id -> prints the result status
  curl -s -XPOST "$1/ScheduledTasks/Running/$3" -H "$2" -o /dev/null
  local s=""
  for _ in $(seq 90); do
    s=$(curl -s "$1/ScheduledTasks/$3" -H "$2" | python3 -c 'import sys,json;d=json.load(sys.stdin);print(d["State"],(d.get("LastExecutionResult") or {}).get("Status"))')
    case "$s" in "Idle None") ;; Idle*) break ;; esac
    sleep 2
  done
  echo "${s#Idle }"
}
