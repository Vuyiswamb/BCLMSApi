# External Home Affairs API

The external integration uses HMAC-SHA256 request signing. It must use HTTPS in UAT and Production.

Create the external system in the superuser-only Settings screen. This creates a dedicated
external user record and an HMAC client. External users are not BCLMS login users.

The shared secret is displayed only once after creation. Store it in the external system's
secret store and send it through a secure channel.

For the legacy app-pool configuration, use double underscores for nested configuration keys:

```text
ExternalHomeAffairs__ClockSkewSeconds
```

The database connection remains supplied by the existing app-pool setting:

```text
ConnectionStrings__BclmsConnection
```

The API reads it through `IConfiguration`; no new connection-string setting is required.

Equivalent hierarchical configuration looks like this:

```json
"ExternalHomeAffairs": { "ClockSkewSeconds": 300 }
```

The caller sends these headers on every request:

```text
X-Bclms-Client-Id
X-Bclms-Timestamp       Unix UTC seconds
X-Bclms-Nonce           A new random value for every request, at least 16 characters
X-Bclms-Signature       Base64url(HMAC-SHA256(secret, canonical string))
```

The canonical string is the following values joined with a single LF (`\n`):

```text
HTTP_METHOD
REQUEST_PATH
RAW_QUERY_STRING
TIMESTAMP
NONCE
```

For example, for `POST /api/external/home-affairs/applications/123/lookup?refresh=true`,
the request path is `/api/external/home-affairs/applications/123/lookup` and the raw query
string is `?refresh=true`.

Requests are rejected when the timestamp is outside the configured clock-skew window, the
signature is invalid, the nonce has already been used, the client ID is not configured, or the
request is not HTTPS outside Development.

The endpoints are:

```text
GET  /api/external/home-affairs/applications/{applicationId}/lookup
POST /api/external/home-affairs/applications/{applicationId}/lookup?refresh=true|false
```
