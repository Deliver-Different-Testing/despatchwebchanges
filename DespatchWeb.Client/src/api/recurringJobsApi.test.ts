/**
 * Recurring jobs API Service Tests
 */

import type {Mock, Mocked} from 'vitest';
import {recurringJobsApi} from './recurringJobsApi';
import {apiClient, downloadBlob} from './client';
import {
    type PaginatedRecurringJobsResponseDto,
    type RecurringJobQuery,
    type SpeedOption,
} from '../types';
import dayjs from 'dayjs';

// Mock the apiClient (including postForBlob and downloadBlob)
vi.mock('./client', () => ({
    apiClient: {
        get: vi.fn(),
        post: vi.fn(),
        postForBlob: vi.fn(),
    },
    downloadBlob: vi.fn(),
}));

const mockApiClient = apiClient as Mocked<typeof apiClient>;
const mockDownloadBlob = downloadBlob as Mock;

describe('recurringJobsApi', () => {
    describe('getPreBookJobs', () => {
        const mockQuery: RecurringJobQuery = {
            order: 'booked',
            orderDirection: 'desc',
            limit: 50,
            page: 1,
            active: true,
        };

        const mockResponseDto: PaginatedRecurringJobsResponseDto = {
            items: [
                {
                    id: 1,
                    booked: '2024-01-15T10:00:00Z',
                    nextDueTime: '2024-01-20T14:00:00Z',
                    client: 'Acme Corp',
                    jobNo: 'RJ-001',
                    clientId: 100,
                    courier: 'Express Courier',
                    speed: 'Same Day',
                    customJobName: 'Weekly delivery',
                    pickupAddress: {
                        addressLine1: 'Warehouse A',
                        addressLine2: '',
                        addressLine3: '',
                        addressLine4: '123 Main St',
                        addressLine5: 'Auckland',
                        addressLine6: '',
                        addressLine7: '1010',
                        addressLine8: '',
                        fullAddress: '123 Main St, Auckland 1010',
                    },
                    deliveryAddress: {
                        addressLine1: 'Client Office',
                        addressLine2: '',
                        addressLine3: '',
                        addressLine4: '456 Business Ave',
                        addressLine5: 'Wellington',
                        addressLine6: '',
                        addressLine7: '6011',
                        addressLine8: '',
                        fullAddress: '456 Business Ave, Wellington 6011',
                    },
                },
                {
                    id: 2,
                    booked: '2024-01-10T09:00:00Z',
                    client: 'Beta Inc',
                    jobNo: 'RJ-002',
                    clientId: 101,
                    courier: 'Standard Delivery',
                    speed: 'Next Day',
                    pickupAddress: {
                        addressLine1: 'Office B',
                        addressLine2: '',
                        addressLine3: '',
                        addressLine4: '789 Park Rd',
                        addressLine5: 'Christchurch',
                        addressLine6: '',
                        addressLine7: '8011',
                        addressLine8: '',
                        fullAddress: '789 Park Rd, Christchurch 8011',
                    },
                    deliveryAddress: {
                        addressLine1: 'Distribution Center',
                        addressLine2: '',
                        addressLine3: '',
                        addressLine4: '321 Industrial Way',
                        addressLine5: 'Hamilton',
                        addressLine6: '',
                        addressLine7: '3200',
                        addressLine8: '',
                        fullAddress: '321 Industrial Way, Hamilton 3200',
                    },
                },
            ],
            total: 2,
            page: 1,
            pages: 1,
        };

        it('should call apiClient.post with correct URL and query', async () => {
            mockApiClient.post.mockResolvedValueOnce(mockResponseDto);

            const result = await recurringJobsApi.getPreBookJobs(mockQuery);

            expect(mockApiClient.post).toHaveBeenCalledWith('job/PreBookJobs', mockQuery, undefined);
            expect(result.items).toHaveLength(2);
            expect(result.total).toBe(2);
            expect(result.page).toBe(1);
            expect(result.pages).toBe(1);
        });

        it('should transform date strings to Date objects', async () => {
            mockApiClient.post.mockResolvedValueOnce(mockResponseDto);

            const result = await recurringJobsApi.getPreBookJobs(mockQuery);

            expect(dayjs.isDayjs(result.items[0].booked)).toBe(true);
            expect(dayjs.isDayjs(result.items[0].nextDueTime)).toBe(true);
            expect(dayjs.isDayjs(result.items[1].booked)).toBe(true);
            expect(result.items[1].nextDueTime).toBeUndefined();
        });

        it('should pass search text filter', async () => {
            mockApiClient.post.mockResolvedValueOnce({...mockResponseDto, items: []});

            const queryWithSearch: RecurringJobQuery = {
                ...mockQuery,
                searchText: 'Acme',
            };

            await recurringJobsApi.getPreBookJobs(queryWithSearch);

            expect(mockApiClient.post).toHaveBeenCalledWith('job/PreBookJobs', queryWithSearch, undefined);
        });

        it('should pass speed filter', async () => {
            mockApiClient.post.mockResolvedValueOnce({...mockResponseDto, items: []});

            const queryWithSpeed: RecurringJobQuery = {
                ...mockQuery,
                speedId: 5,
            };

            await recurringJobsApi.getPreBookJobs(queryWithSpeed);

            expect(mockApiClient.post).toHaveBeenCalledWith('job/PreBookJobs', queryWithSpeed, undefined);
        });

        it('should pass courier filter', async () => {
            mockApiClient.post.mockResolvedValueOnce({...mockResponseDto, items: []});

            const queryWithCourier: RecurringJobQuery = {
                ...mockQuery,
                courierId: 10,
            };

            await recurringJobsApi.getPreBookJobs(queryWithCourier);

            expect(mockApiClient.post).toHaveBeenCalledWith('job/PreBookJobs', queryWithCourier, undefined);
        });

        it('should pass days of week filter', async () => {
            mockApiClient.post.mockResolvedValueOnce({...mockResponseDto, items: []});

            const queryWithDays: RecurringJobQuery = {
                ...mockQuery,
                daysOfWeek: 31, // Mon-Fri bitmask
            };

            await recurringJobsApi.getPreBookJobs(queryWithDays);

            expect(mockApiClient.post).toHaveBeenCalledWith('job/PreBookJobs', queryWithDays, undefined);
        });

        it('should propagate errors from apiClient', async () => {
            const error = {status: 500, statusText: 'Internal Server Error', message: 'Server error'};
            mockApiClient.post.mockRejectedValueOnce(error);

            await expect(recurringJobsApi.getPreBookJobs(mockQuery)).rejects.toEqual(error);
        });
    });

    describe('getSpeedList', () => {
        const mockSpeedOptions: SpeedOption[] = [
            {id: 1, text: 'Same Day'},
            {id: 2, text: 'Next Day'},
            {id: 3, text: 'Economy'},
        ];

        it('should call apiClient.get with correct URL', async () => {
            mockApiClient.get.mockResolvedValueOnce(mockSpeedOptions);

            const result = await recurringJobsApi.getSpeedList();

            expect(mockApiClient.get).toHaveBeenCalledWith('job/SpeedList', undefined, undefined);
            expect(result).toEqual(mockSpeedOptions);
        });

        it('should return array of speed options', async () => {
            mockApiClient.get.mockResolvedValueOnce(mockSpeedOptions);

            const result = await recurringJobsApi.getSpeedList();

            expect(result).toHaveLength(3);
            expect(result[0]).toEqual({id: 1, text: 'Same Day'});
        });

        it('should propagate errors from apiClient', async () => {
            const error = {status: 500, statusText: 'Internal Server Error', message: 'Server error'};
            mockApiClient.get.mockRejectedValueOnce(error);

            await expect(recurringJobsApi.getSpeedList()).rejects.toEqual(error);
        });
    });

    describe('exportToCsv', () => {
        const mockQuery: RecurringJobQuery = {
            order: 'booked',
            orderDirection: 'desc',
            limit: 50,
            page: 1,
            active: true,
        };

        it('should call apiClient.postForBlob with correct URL and query', async () => {
            const mockBlob = new Blob(['csv,data'], {type: 'text/csv'});
            mockApiClient.postForBlob.mockResolvedValueOnce({
                data: mockBlob,
                headers: {},
            });

            await recurringJobsApi.exportToCsv(mockQuery);

            expect(mockApiClient.postForBlob).toHaveBeenCalledWith('job/RecurringJobsExportCsv', mockQuery);
        });

        it('should call downloadBlob with correct fallback filename for active jobs', async () => {
            const mockBlob = new Blob(['csv,data'], {type: 'text/csv'});
            const mockResponse = { data: mockBlob, headers: {} };
            mockApiClient.postForBlob.mockResolvedValueOnce(mockResponse);

            await recurringJobsApi.exportToCsv(mockQuery);

            expect(mockDownloadBlob).toHaveBeenCalledWith(mockResponse, 'recurring-jobs-active.csv');
        });

        it('should call downloadBlob with correct fallback filename for inactive jobs', async () => {
            const mockBlob = new Blob(['csv,data'], {type: 'text/csv'});
            const mockResponse = { data: mockBlob, headers: {} };
            mockApiClient.postForBlob.mockResolvedValueOnce(mockResponse);

            const inactiveQuery = {...mockQuery, active: false};
            await recurringJobsApi.exportToCsv(inactiveQuery);

            expect(mockDownloadBlob).toHaveBeenCalledWith(mockResponse, 'recurring-jobs-inactive.csv');
        });

        it('should propagate errors from apiClient', async () => {
            const error = new Error('Network Error');
            mockApiClient.postForBlob.mockRejectedValueOnce(error);

            await expect(recurringJobsApi.exportToCsv(mockQuery)).rejects.toThrow('Network Error');
        });
    });

    describe('getDeliveryJourney', () => {
        const originalTimeZone = (window as never as {TimeZone?: string}).TimeZone;
        afterEach(() => {
            (window as never as {TimeZone?: string}).TimeZone = originalTimeZone;
        });

        const mockJourneyDto = {
            breakdown: {total: 1, completed: 1, voided: 0, pending: 0},
            runs: [
                {
                    parentJobId: 10,
                    parentJobNumber: 'RJ-010',
                    serviceDate: '2026-06-18T09:30:00+12:00',
                    status: 'Completed',
                    miles: 12,
                    pod: {time: '2026-06-18T15:45:00+12:00', signedBy: 'J. Doe'},
                    children: [],
                },
            ],
        };

        it('sends bookingId and the tenant timezone', async () => {
            (window as never as {TimeZone?: string}).TimeZone = 'New Zealand Standard Time';
            mockApiClient.get.mockResolvedValueOnce(mockJourneyDto);

            await recurringJobsApi.getDeliveryJourney(42);

            expect(mockApiClient.get).toHaveBeenCalledWith(
                'job/GetRecurringJobDeliveryJourney',
                {bookingId: 42, timeZone: 'New Zealand Standard Time'},
                undefined,
            );
        });

        it('preserves wall-clock service and POD times regardless of browser timezone', async () => {
            mockApiClient.get.mockResolvedValueOnce(mockJourneyDto);

            const result = await recurringJobsApi.getDeliveryJourney(42);

            // parseDateFromApi keeps the wall-clock + offset the backend sent, rather than
            // re-projecting the instant into the test runner's local zone (the bare-dayjs bug).
            const run = result.runs[0];
            expect(run.serviceDate.format('YYYY-MM-DD HH:mm')).toBe('2026-06-18 09:30');
            expect(run.serviceDate.utcOffset()).toBe(720); // +12:00
            expect(run.pod?.time.format('YYYY-MM-DD HH:mm')).toBe('2026-06-18 15:45');
            expect(run.pod?.time.utcOffset()).toBe(720);
        });
    });
});
