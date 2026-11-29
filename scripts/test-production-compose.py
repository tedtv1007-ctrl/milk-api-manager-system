"""Exercise production preflight with isolated dummy inputs, not deployment credentials."""

import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]


class ProductionComposeTests(unittest.TestCase):
    def run_check(self, **overrides):
        variables = """MILK_DB_CONNECTION APISIX_ADMIN_KEY APISIX_PUBLIC_URL PROMETHEUS_URL
                       LOGSTASH_URL OIDC_AUTHORITY OIDC_GROUP_CLAIM OIDC_ADMIN_GROUP OIDC_OPERATOR_GROUP
                       OIDC_VIEWER_GROUP OIDC_API_AUDIENCE API_AUTH_KEY ADMIN_ORIGIN OIDC_TOKEN_SCOPE
                       ADMIN_HOST ADMIN_TLS_PASSWORD OIDC_CLIENT_ID OIDC_CLIENT_SECRET OIDC_API_SCOPE"""
        env = dict(os.environ, **dict.fromkeys(variables.split(), "fixture"))
        with tempfile.TemporaryDirectory() as directory:
            fixture = Path(directory, "fixture")
            fixture.touch()
            env.update(COMPOSE_DISABLE_ENV_FILE="1", USE_TEST_MODE="false", USE_DEMO_AUTH="false",
                       ADMIN_TLS_PFX=str(fixture), APISIX_ADMIN_URL="https://gateway.invalid/apisix/admin/")
            env.update(overrides)
            return subprocess.run([sys.executable, str(ROOT / "scripts" / "check-production-compose.py")],
                                  env=env, text=True, capture_output=True)

    def test_isolated_deployment(self):
        result = self.run_check()
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_rejects_demo_and_missing_secret(self):
        for overrides, reason in [({"USE_DEMO_AUTH": "true"}, "demo authentication"),
                                  ({"OIDC_CLIENT_SECRET": ""}, "Cannot render")]:
            with self.subTest(reason=reason):
                result = self.run_check(**overrides)
                self.assertNotEqual(result.returncode, 0)
                self.assertIn(reason, result.stderr)


if __name__ == "__main__":
    unittest.main()
