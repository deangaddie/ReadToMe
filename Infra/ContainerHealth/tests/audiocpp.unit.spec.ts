import { expect, test } from "@playwright/test";
import { DetailRunController } from "../src/run-controller";
import {
  AUDIOCPP_MODELS,
  AUDIOCPP_REFERENCE_LIMIT_BYTES,
  createAudioCppAdapter,
  parseAudioCppModels,
  ServiceFailure,
  type FormValues,
  type ProgressEvent
} from "../src/service-adapter";
import { buildWav } from "./fixtures/wav-fixture";

const adapter = createAudioCppAdapter(() => 0.5);

function reference(name = "voice.wav", type = "audio/wav", bytes: Uint8Array = buildWav()): File {
  return new File([bytes], name, { type });
}

function values(overrides: Record<string, string | File | null> = {}): FormValues {
  return Object.freeze({ ...adapter.initialValues(), ...overrides }) as FormValues;
}

function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), { status, headers: { "content-type": "application/json" } });
}

function modelList(loaded: string | undefined): Response {
  return json({ object: "list", data: AUDIOCPP_MODELS.map(({ id, family, task }) => ({ id, family, task, loaded: id === loaded })) });
}

function wavResponse(): Response {
  return new Response(buildWav({ samples: 12 }), { status: 200, headers: { "content-type": "audio/wav" } });
}

interface Captured { readonly body: Record<string, unknown>; readonly progress: ProgressEvent[] }

/** Runs one generation against a fake audio.cpp: the loaded-model check, then the speech request. */
async function run(formValues: FormValues, options: { loaded?: string; speech?: () => Response } = {}): Promise<Captured & { execution: Awaited<ReturnType<typeof adapter.execute>> }> {
  let body: Record<string, unknown> | undefined;
  const progress: ProgressEvent[] = [];
  const execution = await adapter.execute(formValues, new AbortController().signal, (event) => progress.push(event), async (input, init) => {
    if (String(input) === "/proxy/audiocpp/v1/models") return modelList(options.loaded);
    expect(String(input)).toBe("/proxy/audiocpp/v1/audio/speech");
    expect(init?.method).toBe("POST");
    body = JSON.parse(String(init?.body)) as Record<string, unknown>;
    return (options.speech ?? wavResponse)();
  });
  if (body === undefined) throw new Error("No speech request captured.");
  return { body, progress, execution };
}

async function failure(formValues: FormValues, speech: () => Response): Promise<ServiceFailure> {
  const error = await run(formValues, { loaded: "breeze", speech }).then(() => undefined, (caught: unknown) => caught);
  if (!(error instanceof ServiceFailure)) throw new Error(`Expected a ServiceFailure, got ${String(error)}`);
  return error;
}

const REFERENCE_BASE64 = Buffer.from(buildWav()).toString("base64");

test("the task select drives which fields are taken", () => {
  expect(adapter.id).toBe("audiocpp");
  expect(adapter.preparationNoun).toBe("models");
  expect(adapter.fields.map(({ key, group, tasks }) => [key, group, tasks ?? "all"])).toEqual([
    ["model", "common", "all"],
    ["task", "common", "all"],
    ["text", "common", "all"],
    ["design_prompt", "common", ["design"]],
    ["instruction", "common", ["clone"]],
    ["reference_audio", "common", ["clone"]],
    ["reference_text", "common", ["clone"]],
    ["seed", "advanced", "all"]
  ]);
  expect(AUDIOCPP_MODELS.map(({ id }) => id)).toEqual(["breeze"]);
  expect(adapter.initialValues().task).toBe("clone");
});

test("the live model list is cross-checked against the fixed table", () => {
  const parse = (...data: object[]) => parseAudioCppModels({ object: "list", data })?.map(({ id, state, runnable, label }) => [id, state, runnable, label]);
  const other = { id: "kokoro", family: "kokoro", task: "tts", loaded: false };
  expect(parse({ id: "breeze", family: "breeze_tts", task: "tts", loaded: true }, other)).toEqual([
    ["breeze", "loaded", true, "breeze — Loaded · Breeze speech and voice design"],
    ["kokoro", "unknown", false, "kokoro — Unknown to the dashboard"]
  ]);
  expect(parse({ id: "breeze", family: "breeze_tts", task: "tts", loaded: false })).toEqual([
    ["breeze", "unloaded", true, "breeze — Not loaded · Breeze speech and voice design"]
  ]);
  expect(parse(other)?.[0]).toEqual(["breeze", "unconfigured", false, "breeze — Not configured"]);
  expect(parse({ id: "breeze", family: "breeze_tts", task: "clon", loaded: false })).toEqual([
    ["breeze", "unknown", false, "breeze — Unexpected breeze_tts/clon"]
  ]);
  for (const malformed of [{}, { object: "list", data: [{ id: "breeze" }] }, { object: "list", data: [{ id: "", loaded: true }] }]) {
    expect(parseAudioCppModels(malformed)).toBeUndefined();
  }
});

test("validation follows the selected task and ignores fields it does not take", () => {
  expect(adapter.validate(values()).errors).toMatchObject({ model: "Choose a prepared model.", text: "Enter text to speak." });
  const errorsFor = (overrides: Record<string, string>) => Object.fromEntries(Object.entries(adapter.validate(values(overrides)).errors).filter(([, message]) => message !== undefined));
  expect(errorsFor({ model: "breeze", task: "clone" })).toEqual({ text: "Enter text to speak.", reference_audio: "Choose a reference audio file.", reference_text: "Enter reference transcript." });
  expect(errorsFor({ model: "breeze", task: "design", text: "hi" })).toEqual({ design_prompt: "Enter design prompt." });
  expect(Object.values(adapter.validate(values({ model: "breeze", task: "design", text: "hi", design_prompt: "calm" })).errors).filter(Boolean)).toEqual([]);

  const oversized = reference("big.wav", "audio/wav", new Uint8Array(AUDIOCPP_REFERENCE_LIMIT_BYTES + 1));
  expect(adapter.validate(values({ model: "breeze", task: "clone", text: "hi", reference_audio: oversized })).errors.reference_audio).toBe("Choose a reference audio file of 5 MiB or less.");
  const flac = adapter.validate(values({ model: "breeze", task: "clone", text: "hi", reference_audio: reference("voice.flac", "audio/flac") }));
  expect(flac.errors.reference_audio).toBeUndefined();
  expect(flac.warnings.reference_audio).toMatch(/WAV and MP3 are the documented inputs/u);

  expect(adapter.validate(values({ model: "breeze", task: "design", text: "hi", seed: "1.5" })).errors.seed).toBe("Enter a whole number.");
  expect(adapter.validate(values({ model: "breeze", task: "design", text: "hi", seed: "2147483648" })).errors.seed).toBe("Enter a seed from 0 to 2147483647.");
  expect(adapter.validate(values({ model: "breeze", task: "design", text: "hi", seed: "42" })).errors.seed).toBeUndefined();
});

test("each task sends its request shape with the app's fixed values", async () => {
  const random = String(Math.floor(0.5 * 2_147_483_647));
  const clone = { reference_audio: reference(), reference_text: "spoken words" };

  expect((await run(values({ model: "breeze", task: "clone", text: "Hello.", ...clone }))).body).toEqual({
    model: "breeze", input: "Hello.", voice_ref: { type: "base64", data: REFERENCE_BASE64 }, reference_text: "spoken words",
    options: { guidance_scale: "1", temperature: "0.9", top_k: "50", top_p: "1", seed: random }
  });
  expect((await run(values({ model: "breeze", task: "clone", text: "Hello.", instruction: " whispering ", ...clone }))).body.options).toEqual({
    guidance_scale: "3", temperature: "0.9", top_k: "50", top_p: "1", instruct: "whispering", seed: random
  });
  expect((await run(values({ model: "breeze", task: "design", text: "Sample.", design_prompt: "A calm narrator", ...clone }))).body).toEqual({
    model: "breeze", input: "Sample.", options: { guidance_scale: "3", instruct: "A calm narrator", seed: random }
  });
  // A field the task does not show is never sent, whatever it still holds.
  expect((await run(values({ model: "breeze", task: "clone", text: "Hello.", design_prompt: "ignored", seed: "7", ...clone }))).body.options).toEqual({
    guidance_scale: "1", temperature: "0.9", top_k: "50", top_p: "1", seed: "7"
  });
});

test("a model that is not loaded runs as a switch, a loaded one as a plain request", async () => {
  const form = values({ model: "breeze", task: "design", text: "Hello.", design_prompt: "calm" });
  const switched = await run(form, { loaded: "other-model" });
  expect(switched.progress[0]).toEqual({ kind: "phase", phase: "switch", status: "started", message: "Switching audio.cpp to breeze and generating; the first request after a switch takes 9–31 s." });
  expect(switched.execution.diagnostic).toContain("Loaded check: breeze not loaded");
  const resident = await run(form, { loaded: "breeze" });
  expect(resident.progress[0]).toMatchObject({ phase: "request", status: "started", message: "Sending the speech request." });
  expect(resident.execution.result).toMatchObject({ kind: "audio", mediaType: "audio/wav", filename: expect.stringMatching(/^read2me-audiocpp-\d{8}T\d{6}Z\.wav$/u) });

  const progress: ProgressEvent[] = [];
  await adapter.execute(form, new AbortController().signal, (event) => progress.push(event), async (input) =>
    String(input).endsWith("/v1/models") ? json({ error: { message: "gone" } }, 500) : wavResponse());
  expect(progress[0]).toMatchObject({ phase: "request" });
});

test("the reference clip never enters the diagnostic", async () => {
  const { execution } = await run(values({ model: "breeze", task: "clone", text: "Hello.", reference_text: "spoken words", reference_audio: reference("clip.wav") }), { loaded: "breeze" });
  expect(execution.diagnostic).not.toContain(REFERENCE_BASE64);
  expect(execution.diagnostic).toContain(`[clip.wav · ${buildWav().byteLength} bytes]`);
});

test("503 server_busy is Busy, not a failure, and other errors keep their categories", async () => {
  const form = values({ model: "breeze", task: "clone", text: "Hello.", reference_text: "spoken words", reference_audio: reference() });
  const busy = await failure(form, () => json({ error: { message: "every loaded model is busy; retry later", type: "server_busy" } }, 503));
  expect(busy).toMatchObject({ category: "busy", status: 503, serviceMessage: "every loaded model is busy; retry later" });

  expect(await failure(form, () => json({ error: { message: "insufficient memory", type: "insufficient_memory" } }, 503))).toMatchObject({ category: "http", status: 503 });
  expect(await failure(form, () => json({ error: { message: "model path does not exist", type: "server_error" } }, 500)))
    .toMatchObject({ category: "http", status: 500, serviceMessage: "model path does not exist" });
  expect(await failure(form, () => json({ kind: "proxy-unavailable", service: "audiocpp" }, 502))).toMatchObject({ category: "unavailable" });
  expect(await failure(form, () => json({ audio: "nope" }))).toMatchObject({ category: "protocol", message: "The service returned a success response that is not audio." });
  expect(await failure(form, () => new Response(new Uint8Array([82, 73, 70, 70]), { headers: { "content-type": "audio/wav" } }))).toMatchObject({ category: "protocol" });
});

test("a Busy run settles as its own neutral outcome", async () => {
  const busyAdapter = { ...adapter, execute: async () => { throw new ServiceFailure({ category: "busy", message: "audio.cpp is generating with another model; run again when it finishes.", status: 503, diagnostic: "503" }); } };
  const controller = new DetailRunController(busyAdapter);
  await controller.submit(values({ model: "breeze", task: "design", text: "Hello.", design_prompt: "calm" }));
  expect(controller.snapshot.status).toBe("busy");
  expect(controller.snapshot.history[0]).toMatchObject({ outcome: "busy", title: "Busy", failureCategory: "busy", message: "audio.cpp is generating with another model; run again when it finishes." });
});

test("the input summary shows only the task's fields, a random seed, and the fixed values", () => {
  const summary = adapter.summarizeInput(values({ model: "breeze", task: "clone", text: "Hello.", reference_text: "spoken words", reference_audio: reference("clip.wav"), design_prompt: "hidden" }));
  expect(summary.map(({ label }) => label)).toEqual(["Model", "Task", "Text to speak", "Instruction", "Reference audio", "Reference transcript", "Seed", "Fixed request values"]);
  expect(summary.find(({ label }) => label === "Seed")?.value).toBe("Random for this run");
  expect(summary.at(-1)?.value).toBe("guidance_scale: 1 · temperature: 0.9 · top_k: 50 · top_p: 1");
});
