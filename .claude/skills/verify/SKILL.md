---
name: verify
description: Run the real gateway stack in isolation and check that management API changes are enforced by APISIX.
---
# Verify against a real gateway

The compose files' test mode mocks APISIX, so it cannot show enforcement. This stack uses real APISIX, etcd and PostgreSQL on its own ports and network.

```bash
cd .claude/skills/verify
docker compose build migrate worker
docker compose up -d                              # add --profile worker for MilkWorker
docker compose --profile worker down -v   # clean up
docker rmi milkverify-backend milkverify-worker
```

- Management API: `http://127.0.0.1:15001/api/...`, header `X-API-KEY: verify-local-key`
- APISIX admin: `http://127.0.0.1:19180/apisix/admin/...`, key from `apisix_conf/config.yaml`
- Create upstreams through the admin API: stable `172.30.77.101:8000`, canary `172.30.77.102:8000`
- Send traffic from fixed client IPs: `docker exec milkverify-c1-1 curl http://apisix:9080/...` (c1 is .50, c2 is .200)
- `upstream.py` echoes the request; `?status=503`, `?forcegzip=1`, `?big=N`; `/_set?code=503` fails its health probe.

Gotchas:
- Set `MSYS_NO_PATHCONV=1` in Git Bash.
- Wait about 1s after a change for APISIX to pick it up.
- Traffic-split is per worker: use 1000+ requests over one connection to measure weights.
- MilkWorker checks for expired keys 30s after it starts, then at a long interval; restart it to trigger a check.
