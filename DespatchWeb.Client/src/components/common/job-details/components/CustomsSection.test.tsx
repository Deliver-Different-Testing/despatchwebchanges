import {screen, waitFor} from '@testing-library/react';
import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {beforeEach, describe, expect, it, vi} from 'vitest';
import {CustomsSection} from './CustomsSection';
import {getJobCustoms, type JobCustomsDto} from '../../../../api/jobApi';
import {renderWithMantine} from '../../../../test/utils';

vi.mock('../../../../api/jobApi', () => ({getJobCustoms: vi.fn()}));

const customs: JobCustomsDto = {
    header: {
        isDocuments: false,
        documentDescription: null,
        reasonForExport: 'PERSONAL_EFFECTS',
        dutiesPaymentType: 'RECIPIENT',
        dutiesAccountNumber: null,
        termsOfSale: 'DAP',
        currency: 'NZD',
        totalCustomsValue: 120,
    },
    lines: [{
        lineNumber: 1, description: 'Wool socks', quantity: 4, quantityUnits: 'PCS', unitPriceAmount: 30,
        currency: 'NZD', weightKg: 0.5, countryOfManufacture: 'NZ', harmonizedCode: '611594', numberOfPieces: 1,
    }],
};

const renderSection = () => {
    const client = new QueryClient({defaultOptions: {queries: {retry: false}}});
    renderWithMantine(
        <QueryClientProvider client={client}>
            <CustomsSection jobId={7}/>
        </QueryClientProvider>,
    );
    return client;
};

describe('CustomsSection', () => {
    beforeEach(() => {
        vi.mocked(getJobCustoms).mockReset();
    });

    it('shows the header and commodity lines', async () => {
        vi.mocked(getJobCustoms).mockResolvedValue(customs);

        renderSection();

        expect(await screen.findByText('Wool socks')).toBeInTheDocument();
        expect(screen.getByText('120.00 NZD')).toBeInTheDocument();
        expect(screen.getByText('Personal effects')).toBeInTheDocument();
        expect(screen.getByText('611594')).toBeInTheDocument();
    });

    it.each([
        ['the job has no customs', () => vi.mocked(getJobCustoms).mockResolvedValue(null)],
        ['loading fails', () => vi.mocked(getJobCustoms).mockRejectedValue({status: 500, message: 'boom'})],
    ])('renders nothing when %s', async (_, arrange) => {
        arrange();

        const client = renderSection();

        await waitFor(() => expect(client.isFetching()).toBe(0));
        expect(screen.queryByText('Customs')).not.toBeInTheDocument();
    });
});
