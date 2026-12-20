# AxonForge read-only Python SDK

Python 3.10+; standard library only. This is source-distributed, not a published PyPI package. Add this folder to your application's import path or vendor the reviewed client file according to repository licensing.

```python
from datetime import datetime, timedelta, timezone
from os import environ
from axonforge_client import AxonForgeClient

client = AxonForgeClient(environ["AXONFORGE_ORIGIN"], environ["AXONFORGE_TOKEN"])
assets = client.assets(page=1, search="Pump", page_size=25)
end = datetime.now(timezone.utc)
# Use a channel UUID obtained from the approved asset handoff.
# trend = client.trend(channel_id, end - timedelta(hours=1), end)
```

A caller obtains a valid session through the approved identity flow and handles its expiry. For CorePlatform use `core_platform=True` with an approved, mapped key; only asset list/detail are supported for that identity. Other endpoints require the appropriate human authorization. No scope IDs are accepted for impersonation, no credentials are stored on disk and no generic request/machine-control method is exposed. TLS validation is standard, redirects are denied and environment proxies are disabled. Explicit loopback HTTP is only for developer fixtures. Responses are bounded, and API errors expose status without response body. Callers should handle token expiry, cancellation at the process level and backoff for transient failures; automatic retries are not performed.

Run tests from this folder: `python3 -m unittest discover -s tests`. The SDK uses actual AxonForge routes, not invented external vendor or Simvora launch APIs. The capture and handoff exports are offline exchange; live integration and entitlements require provider-specific contracts.
