import {legDefaultsFor} from './quoteLegDefaults';

describe('legDefaultsFor', () => {
    it('takes town, state and ZIP from the address and never the street', () => {
        const result = legDefaultsFor(
            {addressLine5: ' St Louis ', addressLine6: 'MO', addressLine7: '63101'}, 42, 'STL');
        expect(result).toEqual({airportId: 42, airportLabel: 'STL', town: 'St Louis', state: 'MO', postCode: '63101'});
    });

    it('is blank when the job has no address or airport', () => {
        expect(legDefaultsFor(undefined, undefined, undefined))
            .toEqual({airportId: null, airportLabel: undefined, town: '', state: '', postCode: ''});
    });
});
