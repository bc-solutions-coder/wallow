FROM python:3.11-alpine@sha256:66efe2080936ef8bc36355278e0df15159d1287a020af34176d0079e9b8d4586
COPY requirements.txt /requirements.txt
RUN --mount=type=secret,id=pip_ca \
    if [ -f /run/secrets/pip_ca ]; then export PIP_CERT=/run/secrets/pip_ca; fi && \
    python -m pip install --disable-pip-version-check --no-cache-dir --only-binary=:all: --require-hashes -r /requirements.txt
COPY --chmod=0444 relay.py /relay.py
USER 65532:65532
CMD ["python", "-B", "/relay.py"]
