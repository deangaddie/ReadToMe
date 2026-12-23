import type {
  AttributionPromptStyle,
  LlmApiType,
  LlmConfigRequest,
  LlmConfigResponse,
} from '@app/api';
import { isAbsoluteUrl } from '@app/shared/config-form';

/**
 * Edit-state for an LLM config: numeric fields are
 * held as text so a blank one means "omit" (the server default applies).
 */
export interface LlmConfigForm {
  name: string;
  apiType: LlmApiType;
  baseUrl: string;
  /** A key the user typed; the host never sends the saved one (ADR 0019). */
  apiKey: string;
  /** The base URL the saved key was entered for; null when no key is saved. */
  savedKeyFor: string | null;
  /** Save clears the saved key. A typed key replaces it instead. */
  removeKey: boolean;
  model: string;
  temperature: string;
  topP: string;
  maxTokens: string;
  frequencyPenalty: string;
  presencePenalty: string;
  /** Paragraphs per attribution request; blank means 1. */
  attributionBatchSize: string;
  promptStyle: AttributionPromptStyle;
  supportsModelSwitch: boolean;
}

export const API_TYPE_LABELS: Record<LlmApiType, string> = {
  OpenAiCompatible: 'OpenAI compatible',
};

export const EMPTY_LLM_FORM: LlmConfigForm = {
  name: '',
  apiType: 'OpenAiCompatible',
  baseUrl: '',
  apiKey: '',
  savedKeyFor: null,
  removeKey: false,
  model: '',
  temperature: '',
  topP: '',
  maxTokens: '',
  frequencyPenalty: '',
  presencePenalty: '',
  attributionBatchSize: '1',
  promptStyle: 'Full',
  supportsModelSwitch: false,
};

const text = (value: number | null): string => (value === null ? '' : String(value));

export function toLlmForm(config: LlmConfigResponse): LlmConfigForm {
  return {
    name: config.name,
    apiType: config.apiType,
    baseUrl: config.baseUrl,
    apiKey: '',
    savedKeyFor: config.hasApiKey ? config.baseUrl : null,
    removeKey: false,
    model: config.model ?? '',
    temperature: text(config.temperature),
    topP: text(config.topP),
    maxTokens: text(config.maxTokens),
    frequencyPenalty: text(config.frequencyPenalty),
    presencePenalty: text(config.presencePenalty),
    attributionBatchSize: text(config.attributionBatchSize),
    promptStyle: config.promptStyle,
    supportsModelSwitch: config.supportsModelSwitch,
  };
}

const NUMBER = /^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?$/;
const WHOLE = /^[+-]?\d+$/;
const INT32_MAX = 2147483647;

/** Blank parses to null; `undefined` means the text is not a number of that kind. */
function parse(value: string, pattern: RegExp): number | null | undefined {
  const trimmed = value.trim();
  if (!trimmed) return null;
  if (!pattern.test(trimmed)) return undefined;
  const parsed = Number(trimmed);
  // The host binds whole numbers to int32, so a larger one cannot be stored.
  return pattern === WHOLE && Math.abs(parsed) > INT32_MAX ? undefined : parsed;
}

/** Scheme, host and port: a saved key goes only to the server it was entered for. */
function isSameServer(a: string, b: string): boolean {
  const origin = (url: string) => (URL.canParse(url.trim()) ? new URL(url.trim()).origin : url);
  return origin(a) === origin(b);
}

/** The saved key can't be kept: the draft's base URL names another server, and no key was typed. */
export function needsKeyAgain(form: LlmConfigForm): boolean {
  return (
    form.savedKeyFor !== null &&
    !form.removeKey &&
    !form.apiKey.trim() &&
    isAbsoluteUrl(form.baseUrl) &&
    !isSameServer(form.savedKeyFor, form.baseUrl)
  );
}

/** The first problem, in a fixed check order; null when valid. */
export function validateLlmForm(form: LlmConfigForm): string | null {
  if (!form.name.trim()) return 'Name is required.';
  if (!form.baseUrl.trim()) return 'Base URL is required.';
  if (!isAbsoluteUrl(form.baseUrl))
    return 'Base URL must be a valid absolute URL (e.g. http://localhost:8080).';
  if (needsKeyAgain(form)) return 'Enter the API key again for the new server, or remove it.';

  if (parse(form.temperature, NUMBER) === undefined) return 'Temperature must be a number.';
  if (parse(form.topP, NUMBER) === undefined) return 'Top P must be a number.';
  if (parse(form.maxTokens, WHOLE) === undefined) return 'Max tokens must be a whole number.';
  if (parse(form.frequencyPenalty, NUMBER) === undefined)
    return 'Frequency penalty must be a number.';
  if (parse(form.presencePenalty, NUMBER) === undefined)
    return 'Presence penalty must be a number.';
  const batch = parse(form.attributionBatchSize, WHOLE);
  if (batch === undefined || (batch !== null && batch < 1))
    return 'Paragraphs per request must be a whole number of 1 or more.';

  return null;
}

/** The config a valid form describes, `id` 0 for one not yet saved. No `apiKey` keeps the saved one. */
export function buildLlmConfig(form: LlmConfigForm, id: number): LlmConfigRequest {
  const key = form.apiKey.trim();
  const num = (value: string, pattern: RegExp) => parse(value, pattern) ?? null;
  return {
    id,
    name: form.name.trim(),
    apiType: form.apiType,
    baseUrl: form.baseUrl.trim(),
    ...(key ? { apiKey: key } : form.removeKey ? { apiKey: null } : {}),
    model: form.model.trim() || null,
    temperature: num(form.temperature, NUMBER),
    topP: num(form.topP, NUMBER),
    maxTokens: num(form.maxTokens, WHOLE),
    frequencyPenalty: num(form.frequencyPenalty, NUMBER),
    presencePenalty: num(form.presencePenalty, NUMBER),
    attributionBatchSize: num(form.attributionBatchSize, WHOLE) ?? 1,
    promptStyle: form.promptStyle,
    supportsModelSwitch: form.supportsModelSwitch,
  };
}

export function sameLlmForm(a: LlmConfigForm, b: LlmConfigForm): boolean {
  return (Object.keys(a) as (keyof LlmConfigForm)[]).every((key) => a[key] === b[key]);
}
