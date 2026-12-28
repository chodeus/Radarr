import Queue from 'typings/Queue';
import AppSectionState, {
  AppSectionFilterState,
  AppSectionItemState,
  PagedAppSectionState,
  TableAppSectionState,
} from './AppSectionState';

export interface QueueStatus {
  totalCount: number;
  count: number;
  unknownCount: number;
  errors: boolean;
  warnings: boolean;
  unknownErrors: boolean;
  unknownWarnings: boolean;
}

export interface QueueDetailsAppState extends AppSectionState<Queue> {
  params: unknown;
}

export interface QueuePagedAppState
  extends AppSectionState<Queue>,
    AppSectionFilterState<Queue>,
    PagedAppSectionState,
    TableAppSectionState {
  isGrabbing: boolean;
  grabbingIds: number[];
  grabError: string | null;
  isRemoving: boolean;
  removingIds: number[];
  removeError: string | null;
}

interface QueueAppState {
  status: AppSectionItemState<QueueStatus>;
  details: QueueDetailsAppState;
  paged: QueuePagedAppState;
  options: {
    includeUnknownMovieItems: boolean;
  };
}

export default QueueAppState;
