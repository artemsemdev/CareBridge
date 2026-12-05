import { spawnSync } from "node:child_process";
import {
  appendFileSync,
  closeSync,
  existsSync,
  fstatSync,
  ftruncateSync,
  mkdirSync,
  openSync,
  readFileSync,
  readSync,
  writeFileSync,
  writeSync,
} from "node:fs";
import path from "node:path";

/**
 * The Docker side of an AppHost run (#276): the logs and the memory use of the containers the run started. The Aspire
 * log (results/aspire.log) has the AppHost's own output, not the containers', so a Service Bus emulator that never
 * becomes healthy is otherwise a black box: these files are what shows why.
 */

/**
 * The Service Bus emulator (`messaging-<suffix>`) and the SQL Server behind it (`messaging-mssql-<suffix>`), named
 * after their Aspire resources. Their logs are kept after every run; the other containers' only when the start fails.
 */
export const messagingContainer = /^messaging(?:-mssql)?-[a-z0-9]+$/;

export interface Container {
  readonly id: string;
  readonly name: string;
  readonly image: string;
  readonly status: string;
}

/** Runs docker and returns its output (stdout and stderr), or an empty string when docker fails or is missing. */
function docker(args: readonly string[]): string {
  const result = spawnSync("docker", args, {
    encoding: "utf8",
    maxBuffer: 64 * 1024 * 1024,
  });
  return result.error === undefined ? `${result.stdout}${result.stderr}` : "";
}

/** The containers among `ids` that still exist. */
export function describeContainers(ids: readonly string[]): Container[] {
  if (ids.length === 0) {
    return [];
  }
  return docker([
    "ps",
    "--all",
    "--format",
    "{{.ID}}\t{{.Names}}\t{{.Image}}\t{{.Status}}",
    ...ids.flatMap((id) => ["--filter", `id=${id}`]),
  ])
    .split("\n")
    .map((line) => line.split("\t"))
    .filter((fields) => fields.length === 4)
    .map(([id = "", name = "", image = "", status = ""]) => ({
      id,
      name,
      image,
      status,
    }));
}

/** The resource a container belongs to: its name without the suffix DCP adds (`messaging-mssql-jmsvsmfq`). */
export function resourceNameOf(containerName: string): string {
  return containerName.replace(/-[a-z0-9]{8}$/, "");
}

/**
 * Masks the run's generated secrets, and any `Password=`/`Pwd=` value: the emulator logs its SQL connection string,
 * password included, when it sets up its databases.
 */
export function maskSecrets(text: string, secrets: readonly string[]): string {
  let masked = text;
  for (const secret of secrets) {
    masked = masked.replaceAll(secret, "***");
  }
  return masked.replace(/\b((?:Password|Pwd)\s*=\s*)[^;'"\s]+/gi, "$1***");
}

/** Appends the CPU and memory use of the running containers among `ids`, under a heading, to `file`. */
export function appendResourceUsage(
  ids: readonly string[],
  file: string,
  heading: string,
): void {
  if (ids.length === 0) {
    return;
  }
  const usage = docker([
    "stats",
    "--no-stream",
    "--format",
    "{{.Name}}\t{{.CPUPerc}}\t{{.MemUsage}}\t{{.MemPerc}}",
    ...ids,
  ]).trim();
  mkdirSync(path.dirname(file), { recursive: true });
  appendFileSync(
    file,
    `## ${heading} (${new Date().toISOString()})\n${usage}\n\n`,
  );
}

/**
 * Writes `docker logs --timestamps` of the run's containers to `<directory>/<resource>.log`, secrets masked: always the
 * emulator's and its SQL Server's, every container's when `all` is set (a failed start). Also lists the containers with
 * their status in `containers.txt`. Returns the files it wrote.
 */
export function captureContainerLogs(options: {
  ids: readonly string[];
  directory: string;
  secrets: readonly string[];
  all: boolean;
}): string[] {
  const containers = describeContainers(options.ids);
  if (containers.length === 0) {
    return [];
  }
  mkdirSync(options.directory, { recursive: true });
  const written: string[] = [];
  const list = path.join(options.directory, "containers.txt");
  writeFileSync(
    list,
    containers
      .map(
        (container) =>
          `${container.id}  ${container.name}  ${container.image}  ${container.status}`,
      )
      .join("\n") + "\n",
  );
  written.push(list);

  for (const container of containers) {
    if (!options.all && !messagingContainer.test(container.name)) {
      continue;
    }
    // Into a file directly, stdout and stderr interleaved as docker returns them, then masked in place.
    const file = path.join(
      options.directory,
      `${resourceNameOf(container.name)}.log`,
    );
    // One descriptor for docker's output and the masking pass, so the file is never reopened by path.
    const descriptor = openSync(file, "w+");
    try {
      spawnSync(
        "docker",
        ["logs", "--timestamps", "--tail", "5000", container.id],
        {
          stdio: ["ignore", descriptor, descriptor],
        },
      );
      const raw = Buffer.alloc(fstatSync(descriptor).size);
      readSync(descriptor, raw, 0, raw.length, 0);
      ftruncateSync(descriptor, 0);
      writeSync(
        descriptor,
        maskSecrets(raw.toString("utf8"), options.secrets),
        0,
      );
    } finally {
      closeSync(descriptor);
    }
    written.push(file);
  }
  return written;
}

/** The last `lines` lines of a file, or undefined when it does not exist. */
export function tailOf(file: string, lines: number): string | undefined {
  if (!existsSync(file)) {
    return undefined;
  }
  return readFileSync(file, "utf8")
    .trimEnd()
    .split("\n")
    .slice(-lines)
    .join("\n");
}
