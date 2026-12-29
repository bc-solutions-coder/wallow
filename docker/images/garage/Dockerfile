FROM dxflrs/garage:v2.6.0 AS garage

FROM alpine:3.25.1
RUN --mount=type=secret,id=proxy_ca \
    if [ -f /run/secrets/proxy_ca ]; then export SSL_CERT_FILE=/run/secrets/proxy_ca; fi && \
    apk upgrade --no-cache && apk add --no-cache gettext
COPY --from=garage /garage /usr/local/bin/garage
COPY garage.toml.template /etc/garage/garage.toml.template
COPY entrypoint.sh /entrypoint.sh
RUN chmod +x /entrypoint.sh

# Rendered from the template at startup; also lets an exec'd CLI (healthchecks)
# find the same config the server is using.
ENV GARAGE_CONFIG_FILE=/etc/garage.toml

VOLUME ["/var/lib/garage/meta", "/var/lib/garage/data"]

ENTRYPOINT ["/entrypoint.sh"]
