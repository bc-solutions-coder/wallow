"""Gunicorn 27 configuration for the private send-only listener."""

import ssl

bind = "0.0.0.0:8443"
certfile = "/run/tls.crt"
keyfile = "/run/tls.key"
umask = 0o077
worker_class = "gateway.GatewayWorker"
workers = 2
timeout = 90
preload_app = True  # Complete provisioning and policy checks before binding.
forwarded_allow_ips = ""
header_map = "refuse"
limit_request_fields = 20
limit_request_field_size = 4096
accesslog = None
errorlog = "/dev/null"


def ssl_context(conf, default_ssl_context_factory):
    context = default_ssl_context_factory()
    context.minimum_version = ssl.TLSVersion.TLSv1_2
    return context


def pre_request(worker, req):
    # Gunicorn joins repeated headers and overwrites Content-Type before WSGI.
    names = [name for name, value in req.headers]
    if len(set(names)) != len(names):
        req.headers.append(("X-DUPLICATE-HEADER", "1"))
