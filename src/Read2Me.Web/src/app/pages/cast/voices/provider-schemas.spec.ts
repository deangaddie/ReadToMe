import { describe, expect, it } from 'bun:test';
import type { ProviderSettingsSchema, SettingsFieldDto } from '@app/api';
import { FIELD_UNSET } from '../../../../testing/settings-fields';
import { toFormSchema } from './provider-schemas';

const WIRE: ProviderSettingsSchema = {
  type: 'Breeze',
  fields: [
    {
      ...FIELD_UNSET,
      key: 'guidanceScale',
      label: 'Guidance Scale',
      kind: 'number',
      min: 1,
      max: 5,
      step: 0.1,
      default: 2,
      help: 'Guidance',
      nullable: false,
    },
    {
      ...FIELD_UNSET,
      key: 'denoise',
      label: 'Denoise',
      kind: 'boolean',
      default: false,
      nullable: false,
    },
    {
      ...FIELD_UNSET,
      key: 'topK',
      label: 'Top K',
      kind: 'number',
      min: 1,
      max: null,
      step: null,
      options: null,
      default: null,
      help: null,
      nullable: true,
    },
  ],
};

describe('toFormSchema', () => {
  it('drops null optionals and keeps nullable only when set', () => {
    const schema = toFormSchema(WIRE);
    expect(schema.fields[0]).toEqual({
      key: 'guidanceScale',
      label: 'Guidance Scale',
      kind: 'number',
      min: 1,
      max: 5,
      step: 0.1,
      default: 2,
      help: 'Guidance',
    });
    expect(schema.fields[2]).toEqual({
      key: 'topK',
      label: 'Top K',
      kind: 'number',
      min: 1,
      default: null,
      nullable: true,
    });
  });

  it("seeds each default from the active config's settingsJson when it names the key", () => {
    const schema = toFormSchema(WIRE, '{"baseUrl":"http://x","guidanceScale":3.5,"denoise":true}');
    expect(schema.fields.map((f) => [f.key, f.default])).toEqual([
      ['guidanceScale', 3.5],
      ['denoise', true],
      ['topK', null],
    ]);
  });

  it('leaves the model out: it belongs to the config, not to a voice', () => {
    const model: SettingsFieldDto = {
      ...FIELD_UNSET,
      key: 'modelId',
      label: 'Model',
      kind: 'string',
      default: 'breeze-design',
      nullable: false,
    };
    const schema = toFormSchema({ ...WIRE, fields: [model, ...WIRE.fields] }, '{"modelId":"mine"}');
    expect(schema.fields.map((f) => f.key)).toEqual(['guidanceScale', 'denoise', 'topK']);
  });

  it('falls back to the recommended defaults on a blank or broken settingsJson', () => {
    expect(toFormSchema(WIRE, '').fields[0]!.default).toBe(2);
    expect(toFormSchema(WIRE, 'nope').fields[0]!.default).toBe(2);
  });
});
