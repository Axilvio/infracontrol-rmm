import {statusText} from '../i18n';
export default function Status({state}:{state:string}){return <span className={'status '+state.toLowerCase()}>{statusText(state)}</span>}
