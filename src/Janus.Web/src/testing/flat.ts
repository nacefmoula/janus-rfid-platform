import { Provider, signal } from '@angular/core';
import { CityService } from '../app/city/city.service';
import { ObjectsService } from '../app/objects/objects.service';

/** Un ordinateur sans 3D : la ville est une image fixe, le lecteur et la borne sont cachés. */
export const WITHOUT_3D: Provider[] = [
  {
    provide: CityService,
    useValue: {
      availability: signal('still'), progress: signal(0), open: () => Promise.resolve(null), giveUp: () => undefined,
      toMeters: (lon: number, lat: number) => [(lon - 10.2) * 89_000, (lat - 36.8) * 111_000]
    }
  },
  { provide: ObjectsService, useValue: { still: signal(true), open: () => Promise.resolve(null) } }
];
