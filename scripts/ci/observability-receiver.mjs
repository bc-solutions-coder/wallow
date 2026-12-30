// Disposable CI collector. Never print credentials or payloads.
import { readFileSync } from "node:fs";
import { createServer } from "node:http";

const services = new Map(
  ["api", "auth", "web"].map((name) => [
    JSON.parse(readFileSync(`/keys/${name}.json`, "utf8")).Authorization,
    `wallow-${  name}`,
  ]),
);
createServer(async (request, response) => {
  const service = services.get(request.headers.authorization);
  const parts = [];
  for await (const chunk of request) {parts.push(chunk);}
  if (
    !service ||
    !Buffer.concat(parts).includes(service) ||
    request.headers["content-type"]?.split(";")[0] !== "application/x-protobuf" ||
    !/^\/v1\/(traces|metrics|logs)$/u.test(request.url)
  ) {
    process.stdout.write("rejected\n");
    response.writeHead(401).end();
    return;
  }
  process.stdout.write(`${service  } ${  request.url  }\n`);
  response.writeHead(200, { "content-type": "application/x-protobuf" }).end();
}).listen(4318, "0.0.0.0");
