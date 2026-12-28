import {reactive} from "vue";
export const state=reactive({navigation:null,loading:false,error:"",locale:sessionStorage.getItem("intranet.locale")||"en-US",query:""});
