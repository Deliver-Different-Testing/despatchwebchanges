import {setSessionContext} from '../../../api/session';
import {sessionContextFixture} from '../../../test/utils/sessionContextFixture';
import {isAgentScopedSession, isNetworkPartnerSession} from './dispatchSession';

describe('dispatchSession', () => {
    it.each([
        {who: 'tenant staff', isNetworkPartner: false, isClientDriver: false, np: false, agentScoped: false},
        {who: 'a network partner', isNetworkPartner: true, isClientDriver: false, np: true, agentScoped: true},
        {who: 'a client driver', isNetworkPartner: false, isClientDriver: true, np: false, agentScoped: true},
    ])('$who: network partner $np, agent scoped $agentScoped', ({isNetworkPartner, isClientDriver, np, agentScoped}) => {
        setSessionContext(sessionContextFixture({isNetworkPartner, isClientDriver}));

        expect(isNetworkPartnerSession()).toBe(np);
        expect(isAgentScopedSession()).toBe(agentScoped);
    });

    it('treats a server that sends no client driver flag as not a client driver', () => {
        const {isClientDriver: _omitted, ...older} = sessionContextFixture();
        setSessionContext(older);

        expect(isAgentScopedSession()).toBe(false);
    });
});
