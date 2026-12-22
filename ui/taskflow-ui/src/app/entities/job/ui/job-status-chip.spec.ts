import { TestBed } from '@angular/core/testing';
import { provideIcons } from '@core/icons/icons';
import openApiDocument from '../../../../../../../src/TaskFlow.Coordinator/openapi.json';
import { JOB_STATUS_VIEWS, JobStatusChip } from './job-status-chip';

describe('JobStatusChip', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideIcons()] });
  });

  it('has a view for exactly the statuses the API documents', () => {
    const documented = openApiDocument.components.schemas.JobHttpResponse.properties.status.enum;

    expect(Object.keys(JOB_STATUS_VIEWS).sort()).toEqual([...documented].sort());
  });

  it('shows the label, the status code and the status color', async () => {
    const fixture = TestBed.createComponent(JobStatusChip);
    fixture.componentRef.setInput('status', 'timed_out');
    await fixture.whenStable();

    const host = fixture.nativeElement as HTMLElement;
    expect(host.textContent.trim()).toBe(JOB_STATUS_VIEWS.timed_out.label);
    expect(host.getAttribute('title')).toBe('timed_out');
    expect(host.style.getPropertyValue('--tf-chip-color')).toBe('var(--tf-status-timed-out)');
  });
});
