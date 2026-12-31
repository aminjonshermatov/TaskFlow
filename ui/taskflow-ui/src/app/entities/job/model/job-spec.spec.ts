import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { form } from '@angular/forms/signals';
import {
  type JobSpecDraft,
  cloneSpec,
  defaultJobSpecDraft,
  draftToSpec,
  jobSpecSchema,
  jobSpecServerErrors,
  parseLocalDateTime,
  serverFieldMessage,
  specFromRequest,
  sameTerms,
  specToDraft,
  termsOf,
  toSubmitRequest,
} from './job-spec';

function draft(overrides: Partial<JobSpecDraft> = {}): JobSpecDraft {
  return { ...defaultJobSpecDraft(), command: 'echo hi', ...overrides };
}

function formOf(value: JobSpecDraft) {
  return TestBed.runInInjectionContext(() => form(signal(value), jobSpecSchema));
}

function errorKinds(value: JobSpecDraft): Record<string, string[]> {
  const spec = formOf(value);
  const kinds: Record<string, string[]> = {};
  for (const error of spec().errorSummary()) {
    const field = Object.entries({
      command: spec.command,
      startAt: spec.startAt,
      timeoutSeconds: spec.timeoutSeconds,
      memoryMiB: spec.memoryMiB,
      cpuCores: spec.cpuCores,
      maxAttempts: spec.maxAttempts,
      retryOn: spec.retryOn,
      backoffSeconds: spec.backoffSeconds,
    }).find(([, tree]) => tree === error.fieldTree)?.[0];
    (kinds[field ?? 'other'] ??= []).push(error.kind);
  }
  return kinds;
}

describe('job spec', () => {
  it('sends params as an object and reads them back from a request and a job', () => {
    const spec = draftToSpec(
      draft({
        params: [
          { name: ' env ', value: 'prod; echo x' },
          { name: 'tag', value: '' },
        ],
      }),
    );

    expect(toSubmitRequest(spec).params).toEqual({ env: 'prod; echo x', tag: '' });
    expect(toSubmitRequest(draftToSpec(draft())).params).toBeUndefined();
    expect(
      specFromRequest({ command: 'true', timeoutSeconds: 5, params: { b: '2', a: '1' } }).params,
    ).toEqual([
      { name: 'a', value: '1' },
      { name: 'b', value: '2' },
    ]);
    expect(specToDraft(spec).params).toEqual([
      { name: 'env', value: 'prod; echo x' },
      { name: 'tag', value: '' },
    ]);
  });

  it('checks param names, values and duplicates', () => {
    const spec = formOf(
      draft({
        params: [
          { name: 'Bad-Name', value: 'x' },
          { name: 'env', value: 'v'.repeat(1001) },
          { name: 'env', value: 'y' },
        ],
      }),
    );

    const kinds = spec()
      .errorSummary()
      .map((error) => error.kind);
    expect(kinds).toEqual(expect.arrayContaining(['paramName', 'paramValue', 'paramsDuplicate']));
  });

  it('turns at-most-once into a single attempt without retries', () => {
    const spec = draftToSpec(draft({ maxAttempts: 7, backoffSeconds: 30 }));

    expect(spec.retry).toEqual({ maxAttempts: 1, retryOn: [], backoffSeconds: 0 });
    expect(spec.startAt).toBeNull();
  });

  it('keeps attempts, reasons in a stable order and backoff for at-least-once', () => {
    const spec = draftToSpec(
      draft({
        mode: 'at-least-once',
        maxAttempts: 4,
        retryOn: { timed_out: true, failed: true, lost: false },
        backoffSeconds: 15,
      }),
    );

    expect(spec.retry).toEqual({
      maxAttempts: 4,
      retryOn: ['failed', 'timed_out'],
      backoffSeconds: 15,
    });
  });

  it('sends a local start time as UTC and ignores it when starting now', () => {
    const local = '2027-01-15T09:30';
    const expected = new Date(2027, 0, 15, 9, 30).toISOString();

    expect(draftToSpec(draft({ startMode: 'at', startAt: local })).startAt).toBe(expected);
    expect(draftToSpec(draft({ startMode: 'now', startAt: local })).startAt).toBeNull();
  });

  it('treats an invalid start time as missing instead of throwing', () => {
    expect(() => draftToSpec(draft({ startMode: 'at', startAt: 'not a date' }))).not.toThrow();
    expect(draftToSpec(draft({ startMode: 'at', startAt: 'not a date' })).startAt).toBeNull();
  });

  it.each([
    ['a number', '1'],
    ['a month name', 'May 1'],
    ['a date without time', '2030-05-01'],
    ['a day past the end of the month', '2030-02-30T10:00'],
    ['hour 24', '2030-05-01T24:00'],
    ['minute 60', '2030-05-01T10:60'],
    ['an offset', '2030-05-01T10:00Z'],
  ])('rejects %s instead of guessing a date', (_case, value) => {
    expect(parseLocalDateTime(value)).toBeNull();
  });

  it('reads the date-time field format as local time, seconds and milliseconds included', () => {
    expect(parseLocalDateTime('2030-05-01T09:30')).toEqual(new Date(2030, 4, 1, 9, 30));
    expect(parseLocalDateTime('2030-05-01T09:30:15.5')).toEqual(
      new Date(2030, 4, 1, 9, 30, 15, 500),
    );
    expect(parseLocalDateTime('2028-02-29T00:00')).toEqual(new Date(2028, 1, 29));
  });

  it('round-trips a spec through the draft', () => {
    const spec = draftToSpec(
      draft({
        startMode: 'at',
        startAt: '2027-01-15T09:30',
        mode: 'at-least-once',
        maxAttempts: 5,
        retryOn: { lost: true, failed: true, timed_out: false },
      }),
    );

    expect(draftToSpec(specToDraft(spec))).toEqual(spec);
  });

  it('builds the request body', () => {
    expect(toSubmitRequest(draftToSpec(draft({ timeoutSeconds: 90 })))).toEqual({
      command: 'echo hi',
      startAt: null,
      timeoutSeconds: 90,
      priority: 'normal',
      retry: { maxAttempts: 1, retryOn: [], backoffSeconds: 0 },
    });
  });

  it('compares terms without the command', () => {
    const a = termsOf(draftToSpec(draft({ command: 'a' })));
    const b = termsOf(draftToSpec(draft({ command: 'b' })));

    expect(sameTerms(a, b)).toBe(true);
    expect(sameTerms(a, termsOf(draftToSpec(draft({ timeoutSeconds: 61 }))))).toBe(false);
  });

  describe('validation', () => {
    it('accepts the defaults with a command', () => {
      expect(formOf(draft())().valid()).toBe(true);
    });

    it('requires a command that is not just whitespace', () => {
      expect(errorKinds(draft({ command: '  \n' }))).toEqual({ command: ['required'] });
    });

    it('bounds the timeout', () => {
      expect(errorKinds(draft({ timeoutSeconds: 0 }))).toEqual({ timeoutSeconds: ['min'] });
      expect(errorKinds(draft({ timeoutSeconds: 86_401 }))).toEqual({ timeoutSeconds: ['max'] });
    });

    it('accepts empty limits and bounds the given ones', () => {
      expect(errorKinds(draft({ memoryMiB: null, cpuCores: null }))).toEqual({});
      expect(errorKinds(draft({ memoryMiB: 16, cpuCores: 0.1 }))).toEqual({});
      expect(errorKinds(draft({ memoryMiB: 15, cpuCores: 0.05 }))).toEqual({
        memoryMiB: ['min'],
        cpuCores: ['min'],
      });
      expect(errorKinds(draft({ memoryMiB: 1_048_577, cpuCores: 257 }))).toEqual({
        memoryMiB: ['max'],
        cpuCores: ['max'],
      });
      expect(errorKinds(draft({ memoryMiB: 100.5 }))).toEqual({ memoryMiB: ['memoryWhole'] });
    });

    it('checks retry fields only for at-least-once', () => {
      const broken = { maxAttempts: 1, backoffSeconds: 9_999 };

      expect(formOf(draft(broken))().valid()).toBe(true);
      expect(errorKinds(draft({ ...broken, mode: 'at-least-once' }))).toEqual({
        maxAttempts: ['min'],
        backoffSeconds: ['max'],
      });
    });

    it('needs at least one retry reason for at-least-once', () => {
      const none = { lost: false, failed: false, timed_out: false };

      expect(errorKinds(draft({ mode: 'at-least-once', retryOn: none }))).toEqual({
        retryOn: ['retryOnEmpty'],
      });
    });

    it('needs a start time only when starting later', () => {
      expect(formOf(draft({ startMode: 'now', startAt: '' }))().valid()).toBe(true);
      expect(errorKinds(draft({ startMode: 'at', startAt: '' }))).toEqual({
        startAt: ['required'],
      });
    });

    it('rejects an invalid start time when starting later', () => {
      expect(errorKinds(draft({ startMode: 'at', startAt: 'not a date' }))).toEqual({
        startAt: ['startAtInvalid'],
      });
      expect(formOf(draft({ startMode: 'now', startAt: 'not a date' }))().valid()).toBe(true);
    });
  });

  it('puts server errors on fields, nested retry keys included, and keeps the rest', () => {
    const spec = formOf(draft());

    const format = (value: number): string => `<${String(value)}>`;
    const { fieldErrors, otherDetails } = jobSpecServerErrors(
      spec,
      {
        Command: ['Command must not be empty.'],
        'Retry.MaxAttempts': ['Max attempts must be between 1 and 10.'],
        '$.timeoutSeconds': ['The JSON value could not be converted.'],
        'Idempotency-Key': ['Idempotency-Key must not be empty.'],
      },
      format,
    );

    expect(
      fieldErrors.map((error) => [error.fieldTree, error.kind, error.message, error.detail]),
    ).toEqual([
      [spec.command, 'server', serverFieldMessage('command', format), 'Command must not be empty.'],
      [
        spec.maxAttempts,
        'server',
        serverFieldMessage('maxAttempts', format),
        'Max attempts must be between 1 and 10.',
      ],
      [
        spec.timeoutSeconds,
        'server',
        serverFieldMessage('timeoutSeconds', format),
        'The JSON value could not be converted.',
      ],
    ]);
    expect(otherDetails).toEqual(['Idempotency-Key must not be empty.']);
  });

  it('formats the limits in server field messages with the given number format', () => {
    const format = (value: number): string => `<${String(value)}>`;

    expect(serverFieldMessage('timeoutSeconds', format)).toContain('<86400>');
    expect(serverFieldMessage('backoffSeconds', format)).toContain('<3600>');
    expect(serverFieldMessage('timeoutSeconds', format)).not.toContain('86400 ');
  });

  it('sends limits only when set, with cores as whole millicores, and reads them back', () => {
    const limited = draft({ memoryMiB: 512, cpuCores: 1.1 });
    const request = toSubmitRequest(draftToSpec(limited));

    expect(request).toMatchObject({ memoryMiB: 512, cpuMillis: 1100 });
    expect(specToDraft(specFromRequest(request))).toMatchObject({ memoryMiB: 512, cpuCores: 1.1 });
    const plain = toSubmitRequest(draftToSpec(draft()));
    expect('memoryMiB' in plain || 'cpuMillis' in plain).toBe(false);
  });

  it('puts server errors of the limits on their fields', () => {
    const spec = formOf(draft());

    const { fieldErrors, otherDetails } = jobSpecServerErrors(
      spec,
      { MemoryMiB: ['too much'], CpuMillis: ['too little'] },
      String,
    );

    expect(fieldErrors.map((error) => error.fieldTree)).toEqual([spec.memoryMiB, spec.cpuCores]);
    expect(otherDetails).toEqual([]);
  });

  it('clones a job: same terms and metadata, start time only while it is still ahead', () => {
    const job = {
      command: 'echo hi',
      name: 'Nightly',
      description: 'Copies data.',
      tags: ['backup'],
      startAt: '2027-01-15T10:00:00Z',
      timeoutSeconds: 90,
      memoryMiB: 256,
      cpuMillis: 1500,
      holdMinutes: 20,
      priority: 'high' as const,
      retry: { maxAttempts: 3, retryOn: ['lost' as const], backoffSeconds: 5 },
      params: { region: 'eu', env: 'prod' },
    };
    const before = Date.parse('2027-01-15T09:59:59Z');
    const after = Date.parse('2027-01-15T10:00:00Z');

    expect(cloneSpec(job, before)).toEqual({
      ...job,
      startAt: '2027-01-15T10:00:00Z',
      inputs: [],
      outputs: [],
      params: [
        { name: 'env', value: 'prod' },
        { name: 'region', value: 'eu' },
      ],
    });
    expect(cloneSpec(job, after).startAt).toBeNull();
    expect(cloneSpec(job, before).retry.retryOn).not.toBe(job.retry.retryOn);
    expect(cloneSpec({ ...job, name: null, description: undefined }, after)).toMatchObject({
      name: null,
      description: null,
    });
  });

  it('clones only own inputs with their paths, and the declared outputs', () => {
    const job = {
      command: 'make',
      name: null,
      tags: [],
      startAt: '2027-01-15T10:00:00Z',
      timeoutSeconds: 60,
      memoryMiB: null,
      cpuMillis: null,
      holdMinutes: null,
      priority: 'normal' as const,
      retry: { maxAttempts: 1, retryOn: [], backoffSeconds: 0 },
      inputs: [
        {
          path: 'inputs/build/dist',
          resourceId: 'r1',
          parentKey: 'build',
          output: 'dist',
          parentStatus: 'succeeded',
        },
        {
          path: 'data/model.bin',
          resourceId: 'r2',
          parentKey: null,
          output: null,
          parentStatus: null,
          resource: {
            id: 'r2',
            name: 'model.bin',
            fileCount: 1,
            files: ['model.bin'],
            status: 'ready',
            size: 1,
            sha256: null,
            createdBy: { kind: 'user', jobId: null, attempt: null, output: null },
            createdAt: '2026-12-29T10:00:00Z',
            expiresAt: '2027-01-05T10:00:00Z',
          },
        },
      ],
      outputs: [{ name: 'dist', path: 'dist', resource: null }],
    };

    const spec = cloneSpec(job, 0);

    expect(spec.inputs).toEqual([
      {
        resourceId: 'r2',
        name: 'model.bin',
        files: ['model.bin'],
        path: 'data/model.bin',
      },
    ]);
    expect(spec.outputs).toEqual([{ name: 'dist', path: 'dist' }]);
    expect(toSubmitRequest(spec)).toMatchObject({
      inputs: [{ resourceId: 'r2', path: 'data/model.bin' }],
      outputs: [{ name: 'dist', path: 'dist' }],
    });
  });

  it('sends how long to keep the sandbox only when it is asked for', () => {
    const kept = draftToSpec(draft({ hold: true, holdMinutes: 30 }));

    expect(toSubmitRequest(kept)).toMatchObject({ holdMinutes: 30 });
    expect(specToDraft(kept)).toMatchObject({ hold: true, holdMinutes: 30 });
    expect(toSubmitRequest(draftToSpec(draft({ holdMinutes: 30 })))).not.toHaveProperty(
      'holdMinutes',
    );
  });

  it('sends the chosen priority and leaves it out when it comes from the run', () => {
    const high = draftToSpec(draft({ priority: 'high' }));

    expect(defaultJobSpecDraft().priority).toBe('normal');
    expect(toSubmitRequest(high)).toMatchObject({ priority: 'high' });
    expect(specToDraft(high).priority).toBe('high');
    expect(toSubmitRequest(draftToSpec(draft({ priority: null })))).not.toHaveProperty('priority');
  });

  it('sends an input without a path when it is left empty, and nothing without resources', () => {
    const spec = draftToSpec(
      draft({
        inputs: [
          { resourceId: 'r', name: 'data.csv', files: ['data.csv'], path: '  ', uploadId: null },
        ],
        outputs: [],
      }),
    );

    expect(toSubmitRequest(spec).inputs).toEqual([{ resourceId: 'r' }]);
    const plain = toSubmitRequest(draftToSpec(draft({})));
    expect('inputs' in plain || 'outputs' in plain).toBe(false);
  });

  it('checks input and output paths, output names and conflicts like the server', () => {
    const spec = formOf(
      draft({
        inputs: [
          { resourceId: 'a', name: 'data', files: ['data/x'], path: '', uploadId: null },
          { resourceId: 'b', name: 'other', files: ['x'], path: 'inputs/data', uploadId: null },
          { resourceId: 'c', name: 'bad', files: null, path: '../etc', uploadId: null },
        ],
        outputs: [
          { name: 'Dist', path: 'out/dist' },
          { name: 'log', path: '' },
          { name: 'log', path: 'out/log' },
        ],
      }),
    );
    const kinds = (field: () => { errors(): readonly { kind: string }[] }) =>
      field()
        .errors()
        .map((e) => e.kind);

    expect(kinds(spec.inputs)).toEqual(['inputsConflict']);
    expect([0, 1, 2].map((index) => kinds(spec.inputs[index]?.path ?? spec.inputs))).toEqual([
      [],
      [],
      ['path'],
    ]);
    expect(kinds(spec.outputs)).toEqual(['outputsDuplicate']);
    expect(kinds(spec.outputs[0]?.name ?? spec.outputs)).toEqual(['outputName']);
    expect(kinds(spec.outputs[1]?.path ?? spec.outputs)).toEqual(['path']);
  });

  it('puts server errors of an input or output path on that field', () => {
    const spec = formOf(
      draft({
        inputs: [{ resourceId: 'a', name: 'data', files: ['data'], path: 'x', uploadId: null }],
        outputs: [{ name: 'dist', path: 'dist' }],
      }),
    );

    const { fieldErrors, otherDetails } = jobSpecServerErrors(
      spec,
      {
        'Inputs[0].Path': ['bad'],
        'Outputs[0].Name': ['bad'],
        Outputs: ['too many'],
        'Inputs[5].Path': ['x'],
      },
      String,
    );

    expect(fieldErrors.map((error) => error.fieldTree)).toEqual([
      spec.inputs[0]?.path,
      spec.outputs[0]?.name,
      spec.outputs,
    ]);
    expect(otherDetails).toEqual(['x']);
  });

  it('sends name, description and tags only when set, trimmed', () => {
    expect(
      toSubmitRequest(
        draftToSpec(
          draft({ name: '  Nightly ', description: '\n line 1\n line 2 \n', tags: ['a', 'b'] }),
        ),
      ),
    ).toMatchObject({ name: 'Nightly', description: 'line 1\n line 2', tags: ['a', 'b'] });

    const plain = toSubmitRequest(draftToSpec(draft({ name: '  ', description: '', tags: [] })));
    expect('name' in plain).toBe(false);
    expect('description' in plain).toBe(false);
    expect('tags' in plain).toBe(false);
  });

  it('round-trips metadata through the draft', () => {
    const spec = draftToSpec(draft({ name: 'n', description: 'd', tags: ['t'] }));

    expect(draftToSpec(specToDraft(spec))).toEqual(spec);
  });

  it('does not let a job be created while one of its inputs is still uploading', () => {
    const spec = formOf(
      draft({
        inputs: [{ resourceId: '', name: 'data', files: ['data.csv'], path: '', uploadId: 'u1' }],
      }),
    );

    expect(
      spec
        .inputs()
        .errors()
        .map((e) => e.kind),
    ).toEqual(['inputsUploading']);
  });

  it('refuses outputs with the same last name and an output inside an input directory', () => {
    const kinds = (value: JobSpecDraft) =>
      formOf(value)
        .outputs()
        .errors()
        .map((e) => e.kind);

    expect(
      kinds(
        draft({
          outputs: [
            { name: 'a', path: 'one/report.txt' },
            { name: 'b', path: 'two/report.txt' },
          ],
        }),
      ),
    ).toEqual(['outputsSameName']);
    expect(
      kinds(
        draft({
          inputs: [{ resourceId: 'r', name: 'data', files: ['x'], path: '', uploadId: null }],
          outputs: [{ name: 'a', path: 'inputs/out' }],
        }),
      ),
    ).toEqual(['outputOverlapsInput']);
  });
});
