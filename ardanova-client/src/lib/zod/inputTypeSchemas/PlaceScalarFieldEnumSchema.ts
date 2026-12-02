import { z } from 'zod';

export const PlaceScalarFieldEnumSchema = z.enum(['id','label','latitude','longitude','locality','region','country','countryCode','serviceRadiusKm','isApproximate','source','createdAt']);

export default PlaceScalarFieldEnumSchema;
