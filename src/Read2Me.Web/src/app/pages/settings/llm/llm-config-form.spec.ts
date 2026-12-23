import { describe, expect, it } from 'bun:test';
import type { LlmConfigRequest, LlmConfigResponse } from '@app/api';
import {
  EMPTY_LLM_FORM,
  type LlmConfigForm,
  buildLlmConfig,
  toLlmForm,
  validateLlmForm,
} from './llm-config-form';

const valid: LlmConfigForm = { ...EMPTY_LLM_FORM, name: 'Local', baseUrl: 'http://localhost:8080' };

describe('LLM config form', () => {
  it('reports the first validation message, checking fields in a fixed order', () => {
    expect(validateLlmForm({ ...valid, name: '  ' })).toBe('Name is required.');
    expect(validateLlmForm({ ...valid, baseUrl: '' })).toBe('Base URL is required.');
    expect(validateLlmForm({ ...valid, baseUrl: 'localhost:8080/v1 x' })).toBe(
      'Base URL must be a valid absolute URL (e.g. http://localhost:8080).',
    );
    expect(validateLlmForm({ ...valid, baseUrl: '/relative' })).toBe(
      'Base URL must be a valid absolute URL (e.g. http://localhost:8080).',
    );
    expect(validateLlmForm({ ...valid, temperature: 'warm' })).toBe(
      'Temperature must be a number.',
    );
    expect(validateLlmForm({ ...valid, topP: '0,9' })).toBe('Top P must be a number.');
    expect(validateLlmForm({ ...valid, maxTokens: '12.5' })).toBe(
      'Max tokens must be a whole number.',
    );
    expect(validateLlmForm({ ...valid, maxTokens: '99999999999' })).toBe(
      'Max tokens must be a whole number.',
    );
    expect(validateLlmForm({ ...valid, frequencyPenalty: 'x' })).toBe(
      'Frequency penalty must be a number.',
    );
    expect(validateLlmForm({ ...valid, presencePenalty: 'x' })).toBe(
      'Presence penalty must be a number.',
    );
    expect(validateLlmForm({ ...valid, attributionBatchSize: '0' })).toBe(
      'Paragraphs per request must be a whole number of 1 or more.',
    );
    expect(validateLlmForm({ ...valid, attributionBatchSize: 'two' })).toBe(
      'Paragraphs per request must be a whole number of 1 or more.',
    );
    expect(validateLlmForm({ ...valid, name: '', temperature: 'warm' })).toBe('Name is required.');
    expect(validateLlmForm(valid)).toBeNull();
  });

  it('accepts blank request parameters and a blank batch size', () => {
    expect(validateLlmForm({ ...valid, attributionBatchSize: ' ', temperature: '' })).toBeNull();
    expect(
      validateLlmForm({ ...valid, temperature: '-0.5', topP: '1e-1', maxTokens: '2048' }),
    ).toBeNull();
  });

  it('builds a config: trims, blanks become null (server default) and batch size defaults to 1', () => {
    const config = buildLlmConfig(
      {
        ...valid,
        name: '  Local  ',
        baseUrl: ' http://localhost:8080 ',
        apiKey: '  ',
        model: ' gemma-4b ',
        temperature: '0.7',
        maxTokens: '512',
        attributionBatchSize: '',
        promptStyle: 'Simple',
        supportsModelSwitch: true,
      },
      9,
    );

    expect(config).toEqual<LlmConfigRequest>({
      id: 9,
      name: 'Local',
      apiType: 'OpenAiCompatible',
      baseUrl: 'http://localhost:8080',
      model: 'gemma-4b',
      temperature: 0.7,
      topP: null,
      maxTokens: 512,
      frequencyPenalty: null,
      presencePenalty: null,
      attributionBatchSize: 1,
      promptStyle: 'Simple',
      supportsModelSwitch: true,
    });
  });

  it.each([
    { does: 'keeps the saved key when none is typed', edit: {}, sent: {} },
    { does: 'replaces it with a typed one', edit: { apiKey: ' sk-2 ' }, sent: { apiKey: 'sk-2' } },
    { does: 'clears a removed one', edit: { removeKey: true }, sent: { apiKey: null } },
    {
      does: 'takes a key typed after Remove',
      edit: { apiKey: 'sk-2', removeKey: true },
      sent: { apiKey: 'sk-2' },
    },
  ])('$does', ({ edit, sent }) => {
    const { apiKey, ...rest } = buildLlmConfig(
      { ...valid, savedKeyFor: valid.baseUrl, ...edit },
      1,
    );
    expect(rest).not.toHaveProperty('savedKeyFor');
    expect(apiKey === undefined ? {} : { apiKey }).toEqual(sent);
  });

  it('asks for the key again only when the server changes', () => {
    const saved = { ...valid, savedKeyFor: 'http://localhost:8080' };
    const again = 'Enter the API key again for the new server, or remove it.';

    expect(validateLlmForm({ ...saved, baseUrl: 'http://LOCALHOST:8080/v1/' })).toBeNull();
    for (const baseUrl of ['http://localhost:9090', 'https://localhost:8080', 'http://x:8080'])
      expect(validateLlmForm({ ...saved, baseUrl })).toBe(again);
    const moved = { ...saved, baseUrl: 'http://x:8080' };
    expect(validateLlmForm({ ...moved, apiKey: 'sk-2' })).toBeNull();
    expect(validateLlmForm({ ...moved, removeKey: true })).toBeNull();
    expect(validateLlmForm({ ...moved, savedKeyFor: null })).toBeNull();
  });

  it('round-trips a config through the form', () => {
    const config: LlmConfigResponse = {
      id: 3,
      name: 'Remote',
      apiType: 'OpenAiCompatible',
      baseUrl: 'https://api.example.com/v1',
      hasApiKey: true,
      model: null,
      temperature: 0,
      topP: 0.95,
      maxTokens: null,
      frequencyPenalty: null,
      presencePenalty: -1,
      attributionBatchSize: 4,
      promptStyle: 'Full',
      supportsModelSwitch: false,
    };

    const form = toLlmForm(config);

    expect(form.temperature).toBe('0');
    expect(form.maxTokens).toBe('');
    const { hasApiKey: _, ...sent } = config;
    expect(form.savedKeyFor).toBe(config.baseUrl);
    expect(buildLlmConfig(form, config.id)).toEqual(sent);
  });

  it('round-trips the Chapter prompt style', () => {
    const form: LlmConfigForm = { ...valid, promptStyle: 'Chapter' };

    const config = buildLlmConfig(form, 4);

    expect(config.promptStyle).toBe('Chapter');
    expect(toLlmForm({ ...config, hasApiKey: false }).promptStyle).toBe('Chapter');
  });
});
