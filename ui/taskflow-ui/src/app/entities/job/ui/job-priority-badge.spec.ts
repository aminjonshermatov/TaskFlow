import { TestBed } from '@angular/core/testing';
import { provideIcons } from '@core/icons/icons';
import openApiDocument from '../../../../../../../src/TaskFlow.Coordinator/openapi.json';
import { JOB_PRIORITIES, type JobPriority, PRIORITY_TEXT } from '../model/job-priority';
import { JobPriorityBadge } from './job-priority-badge';

describe('JobPriorityBadge', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideIcons()] });
  });

  async function render(priority: JobPriority): Promise<HTMLElement> {
    const fixture = TestBed.createComponent(JobPriorityBadge);
    fixture.componentRef.setInput('priority', priority);
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  it('knows exactly the priorities the API documents', () => {
    const documented = openApiDocument.components.schemas.JobHttpResponse.properties.priority.enum;

    expect([...JOB_PRIORITIES].sort()).toEqual([...documented].sort());
  });

  it('names a raised or lowered priority in words, not only by color', async () => {
    for (const priority of ['high', 'low'] as const) {
      const host = await render(priority);

      expect(host.querySelector(`.tf-job-priority--${priority}`)).not.toBeNull();
      expect(host.textContent).toContain(PRIORITY_TEXT[priority]);
      expect(host.querySelector('mat-icon svg')).not.toBeNull();
    }
  });

  it('shows nothing for the usual priority', async () => {
    expect((await render('normal')).children).toHaveLength(0);
  });
});
