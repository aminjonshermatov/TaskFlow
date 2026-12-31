import type { NodePositionHttp } from '@core/api/generated/models/node-position-http';
import type { SubmitRunTaskHttpRequest } from '@core/api/generated/models/submit-run-task-http-request';
import type { TemplateHttpResponse } from '@core/api/generated/models/template-http-response';
import type { TemplateParamHttpRequest } from '@core/api/generated/models/template-param-http-request';
import type { TemplateSummaryHttpResponse } from '@core/api/generated/models/template-summary-http-response';
import type { TemplateVersionHttpResponse } from '@core/api/generated/models/template-version-http-response';
import type { TemplateVersionSummaryHttpResponse } from '@core/api/generated/models/template-version-summary-http-response';
import { type JobPriority, PRIORITY_TEXT } from '@entities/job/model/job-priority';
import { type RunLayout, layoutFromPositions } from '@entities/run/model/run-layout';

export type Template = TemplateHttpResponse;
export type TemplateVersion = TemplateVersionHttpResponse;
export type TemplateSummary = TemplateSummaryHttpResponse;
export type TemplateVersionSummary = TemplateVersionSummaryHttpResponse;
export type TemplateParam = TemplateParamHttpRequest;
export type TemplateTask = SubmitRunTaskHttpRequest;
export type NodePosition = NodePositionHttp;

export { PARAM_ENV_PREFIX } from '@shared/params/param-env';
export const PARAM_NAME_PATTERN = /^[a-z][a-z0-9_]{0,31}$/;
export const PARAM_VALUE_MAX = 1000;
export const TEMPLATE_NAME_MAX = 100;

export function templatePriorityText(priority: JobPriority | null | undefined): string {
  return $localize`:@@template.priorityDefault:как в шаблоне (${PRIORITY_TEXT[priority ?? 'normal']}:priority:)`;
}

export function templateEdges(
  tasks: readonly TemplateTask[],
): readonly (readonly [string, string])[] {
  return tasks.flatMap((task) =>
    (task.dependsOn ?? []).map((parent) => [parent, task.key] as const),
  );
}

export function hasFullLayout(version: Pick<TemplateVersion, 'definition' | 'layout'>): boolean {
  return version.definition.tasks.every((task) => Object.hasOwn(version.layout, task.key));
}

export function versionLayout(
  version: Pick<TemplateVersion, 'definition' | 'layout'>,
  idOf: (key: string) => string = (key) => key,
): RunLayout | null {
  if (!hasFullLayout(version)) {
    return null;
  }
  const nodes = version.definition.tasks.map((task) => {
    const position = version.layout[task.key] ?? { x: 0, y: 0 };
    return { id: idOf(task.key), x: position.x, y: position.y };
  });
  const edges = templateEdges(version.definition.tasks).map(
    ([parent, child]) => [idOf(parent), idOf(child)] as const,
  );
  return layoutFromPositions(nodes, edges);
}

export function paramDefaults(params: readonly TemplateParam[]): Record<string, string> {
  return Object.fromEntries(
    params.flatMap((param) => (param.default == null ? [] : [[param.name, param.default]])),
  );
}

export function overriddenIn(tasks: readonly TemplateTask[], name: string): readonly string[] {
  return tasks.filter((task) => Object.hasOwn(task.params ?? {}, name)).map((task) => task.key);
}
