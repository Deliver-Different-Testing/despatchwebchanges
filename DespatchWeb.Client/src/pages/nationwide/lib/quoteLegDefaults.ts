import type {IAddressViewModel} from '../../../types/interfaces/job.interface';
import type {LegDefaults} from '../../../components/dialogs/request-agent-quotes-dialog/RequestAgentQuotesDialog';

/** Town, state and ZIP only: agents never see the street, company or contact. US layout: line 5 city, 6 state, 7 ZIP. */
export function legDefaultsFor(
    address: Pick<IAddressViewModel, 'addressLine5' | 'addressLine6' | 'addressLine7'> | undefined,
    airportId: number | undefined,
    airportLabel: string | undefined,
): LegDefaults {
    return {
        airportId: airportId ?? null,
        airportLabel,
        town: address?.addressLine5?.trim() ?? '',
        state: address?.addressLine6?.trim() ?? '',
        postCode: address?.addressLine7?.trim() ?? '',
    };
}
