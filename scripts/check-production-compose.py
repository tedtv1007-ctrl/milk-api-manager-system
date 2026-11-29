"""Check the rendered production deployment without starting containers or printing secrets."""

import json
import subprocess
import sys
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]


def check(model):
    services = model.get("services", {})
    if set(services) != {"migrate", "milk-backend", "milk-worker", "milk-admin-ui"}:
        raise ValueError("Expected only the migration, backend, worker and admin UI services.")
    for name, service in services.items():
        env = service.get("environment", {})
        if env.get("DOTNET_ENVIRONMENT") != "Production" or env.get("ASPNETCORE_ENVIRONMENT") != "Production":
            raise ValueError(f"{name}: both environment names must be Production.")
        if any(str(env.get(key, "false")).lower() != "false" for key in
               ("USE_TEST_MODE", "USE_DEMO_AUTH", "Database__UseInMemory")):
            raise ValueError(f"{name}: demo authentication, test mode and in-memory storage must be disabled.")
        if service.get("network_mode") == "host":
            raise ValueError(f"{name}: host networking is not allowed.")
        ports = service.get("ports", [])
        if name != "milk-admin-ui":
            if ports:
                raise ValueError(f"{name}: no host ports may be published.")
            if not env.get("APISIX_ADMIN_URL", "").startswith("https://"):
                raise ValueError(f"{name}: APISIX_ADMIN_URL must use HTTPS.")
            continue
        if any(key in env for key in ("API_AUTH_KEY", "BackendApiKey", "APISIX_ADMIN_KEY")):
            raise ValueError("milk-admin-ui: do not supply a machine or gateway key.")
        if len(ports) != 1 or (ports[0].get("host_ip"), str(ports[0].get("published")),
                                ports[0].get("target"), ports[0].get("protocol")) != ("127.0.0.1", "8443", 8443, "tcp"):
            raise ValueError("milk-admin-ui: publish only 127.0.0.1:8443 to TCP 8443.")


def main():
    result = subprocess.run(
        ["docker", "compose", "-f", "docker-compose.production.yml", "config", "--format", "json"],
        cwd=ROOT, capture_output=True, check=False,
    )
    if result.returncode:
        sys.exit("Cannot render production Compose. Check required inputs with docker compose -f docker-compose.production.yml config --quiet.")
    try:
        check(json.loads(result.stdout))
    except ValueError as error:
        sys.exit(str(error))
    print("Production Compose configuration passed; no services were started.")


if __name__ == "__main__":
    main()
