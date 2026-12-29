import { InjectionToken, inject } from '@angular/core';
import { fillPath } from '@core/api/api-paths';
import { ApiConfiguration } from '@core/api/generated/api-configuration';
import { downloadResourceContent } from '@core/api/generated/fn/resources/download-resource-content';

export type ResourceContentUrl = (resourceId: string) => string;

export const RESOURCE_CONTENT_URL = new InjectionToken<ResourceContentUrl>('RESOURCE_CONTENT_URL', {
  providedIn: 'root',
  factory: () => {
    const rootUrl = inject(ApiConfiguration).rootUrl;
    return (resourceId) => `${rootUrl}${fillPath(downloadResourceContent.PATH, { resourceId })}`;
  },
});
