/** The inquiries feature's public contract. See `docs/development/frontend-setup.md`. */
export {
  inquiriesGetAllOptions,
  inquiryPages,
  readInquiryScope,
  type InquiryScope,
  inquiriesGetByIdOptions,
  inquiriesGetCommentsOptions,
} from "./api";
export { CreateInquiryForm } from "./components/CreateInquiryForm";
export { InquiryDetail } from "./components/InquiryDetail";
export { InquiryList } from "./components/InquiryList";
