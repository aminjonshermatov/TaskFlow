import { TestBed } from '@angular/core/testing';
import type { RunTask, TaskLinks } from '../model/run';
import { RunTaskDeps, TRIGGER_RULE_SHORT, TRIGGER_RULE_TEXT } from './run-task-deps';

function task(
  jobId: string,
  status: RunTask['status'],
  triggerRule: RunTask['triggerRule'] = 'all_success',
): RunTask {
  return {
    jobId,
    key: jobId,
    name: null,
    status,
    triggerRule,
    currentAttempt: 0,
    reopens: 0,
    outputs: [],
  };
}

describe('RunTaskDeps', () => {
  function render(links: TaskLinks) {
    const fixture = TestBed.createComponent(RunTaskDeps);
    fixture.componentRef.setInput('links', links);
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    const picked: string[] = [];
    fixture.componentInstance.selectJob.subscribe((jobId) => picked.push(jobId));
    return { fixture, element, picked };
  }

  it('marks the parent that made a skipped task impossible and lets the user jump to it', () => {
    const { element, picked } = render({
      task: task('deploy', 'upstream_failed'),
      parents: [task('test', 'failed'), task('lint', 'succeeded')],
      children: [task('notify', 'upstream_failed')],
    });

    expect(element.querySelector('.tf-run-task-deps__why--skipped')).not.toBeNull();
    const buttons = Array.from(element.querySelectorAll('button'));
    expect(buttons.map((button) => button.getAttribute('class'))).toEqual([
      'tf-run-task-deps__task tf-run-task-deps__task--marked',
      'tf-run-task-deps__task',
      'tf-run-task-deps__task',
    ]);
    const rule = element.querySelector('.tf-run-task-deps__rule-name');
    expect(rule?.textContent.trim()).toBe(TRIGGER_RULE_SHORT.all_success);
    expect(rule?.getAttribute('title')).toBe(TRIGGER_RULE_TEXT.all_success);
    expect(element.querySelector('.tf-run-task-deps__rule-id')?.textContent).toBe('all_success');

    buttons[0]?.click();
    buttons[2]?.click();
    expect(picked).toEqual(['test', 'notify']);
  });

  it('marks the parents a blocked task still waits for', () => {
    const { element } = render({
      task: task('report', 'blocked', 'all_done'),
      parents: [task('test', 'failed'), task('lint', 'running')],
      children: [],
    });

    expect(element.querySelector('.tf-run-task-deps__why--waiting')).not.toBeNull();
    expect(element.querySelectorAll('.tf-run-task-deps__task--marked')).toHaveLength(1);
    expect(element.querySelector('.tf-run-task-deps__rule-name')?.textContent.trim()).toBe(
      TRIGGER_RULE_SHORT.all_done,
    );
  });

  it('shows no rule for a root task and no explanation once a task has started', () => {
    const root = render({ task: task('fetch', 'running'), parents: [], children: [] });
    expect(root.element.querySelector('.tf-run-task-deps__rule-name')).toBeNull();

    const started = render({
      task: task('build', 'running'),
      parents: [task('fetch', 'succeeded')],
      children: [],
    });
    expect(started.element.querySelector('.tf-run-task-deps__why')).toBeNull();
    expect(started.element.querySelectorAll('.tf-run-task-deps__task--marked')).toHaveLength(0);
  });
});
